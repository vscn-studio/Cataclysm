using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Cataclysm;

internal sealed class VolcanicAtmosphere : IDisposable
{
    const string Key="cataclysm-ash";
    readonly ICoreClientAPI api;
    readonly AmbientModifier modifier=new AmbientModifier().EnsurePopulated();
    readonly Harmony patches=new("cataclysm.volcanicclouds");
    static volatile VolcanicAir[] cloudFields=[];
    static volatile TornadoSky[] storms=[];
    static volatile int tileSize=50;
    [ThreadStatic] static float tileAsh;
    [ThreadStatic] static float tileStorm;
    float sky,haze;
    static readonly float[] ashTint=[.51f,.45f,.37f], stormTint=[.39f,.44f,.48f];

    public VolcanicAtmosphere(ICoreClientAPI api)
    {
        this.api=api;
        // Both 1.23 cloud renderers sample these three values in sequence for each tile.
        void Hook(string method,string postfix)=>patches.Patch(AccessTools.Method(typeof(WeatherDataReaderPreLoad),method),
            postfix:new HarmonyMethod(typeof(VolcanicAtmosphere),postfix));
        Hook(nameof(WeatherDataReaderPreLoad.GetBlendedCloudThicknessAt),nameof(Thickness));
        Hook(nameof(WeatherDataReaderPreLoad.GetBlendedCloudBrightness),nameof(Brightness));
        Hook(nameof(WeatherDataReaderPreLoad.GetBlendedCloudOpaqueness),nameof(Opacity));
        Hook(nameof(WeatherDataReaderPreLoad.GetBlendedThinCloudModeness),nameof(Thin));
        Hook(nameof(WeatherDataReaderPreLoad.GetBlendedUndulatingCloudModeness),nameof(Undulation));
        foreach (var renderer in new[]{typeof(CloudRenderer),typeof(FluffyClouds.CloudRendererMap)})
            patches.Patch(AccessTools.Method(renderer,"LerpTileValue"),prefix:new HarmonyMethod(typeof(VolcanicAtmosphere),nameof(TileBlend)));
        api.Event.OnGetWindSpeed+=StormWind;
        modifier.CloudDensity.Value=.97f;
        modifier.CloudBrightness.Value=.28f;
        modifier.SceneBrightness.Value=.39f;
        modifier.FogBrightness.Value=.77f;
        modifier.FogColor.Value=ashTint;
        modifier.FogDensity.Value=.019f;
        modifier.FogMin.Value=.055f;
    }
    static void Thickness(int cloudTileX,int cloudTileZ,ref double __result)
    {
        tileAsh=tileStorm=0;
        double x=(cloudTileX+.5)*tileSize,z=(cloudTileZ+.5)*tileSize;
        foreach (var field in cloudFields)
            tileAsh=Math.Max(tileAsh,field.CloudAt(x,z));
        foreach (var storm in storms) tileStorm=Math.Max(tileStorm,storm.CloudAt(x,z));
        __result=Math.Max(__result,Math.Max(tileAsh*.98,tileStorm*.62));
    }
    static void Brightness(ref double __result)=>__result*=1-Math.Max(.60*tileAsh,.43*tileStorm);
    static void Opacity(ref double __result)=>__result=Math.Max(__result,Math.Max(.97*tileAsh,.72*tileStorm));
    static void Thin(ref double __result)=>__result*=1-tileStorm;
    static void Undulation(ref double __result)=>__result=Math.Max(__result,tileStorm*.18);
    static void TileBlend(ref int changeSpeed)
    {
        if (tileStorm>.001f) changeSpeed=Math.Max(changeSpeed,1200);
    }
    static void StormWind(Vec3d pos,ref Vec3d wind)
    {
        foreach (var field in storms) field.AddWind(pos.X,pos.Z,ref wind);
    }
    public void Update(VolcanicAir[] fields,AshExposure air,float winter,TornadoSky[] tornadoes,float storm,float dt)
    {
        cloudFields=fields;
        storms=tornadoes;
        if ((fields.Length>0 || storms.Length>0) && api.ModLoader.GetModSystem<WeatherSystemClient>()?.cloudRenderer is {} renderer)
            tileSize=Math.Max(1,renderer.CloudTileSize);
        float blend=1-MathF.Exp(-2.2f*Math.Clamp(dt,0,1));
        sky+=(Math.Max(Math.Max(air.Sky,winter*.57f),storm*.80f)-sky)*blend;
        haze+=(Math.Max(air.Haze,winter*.30f)-haze)*blend;
        var modifiers=api.Ambient.CurrentModifiers;
        if (Math.Max(sky,haze)<.002f) { modifiers.Remove(Key); return; }
        modifier.FogColor.Value=storm>Math.Max(air.Sky,winter) ? stormTint : ashTint;
        modifier.CloudBrightness.Value=storm>Math.Max(air.Sky,winter) ? .56f : .28f;
        modifier.SceneBrightness.Value=storm>Math.Max(air.Sky,winter) ? .55f : .39f;
        modifier.CloudBrightness.Weight=modifier.SceneBrightness.Weight=sky;
        // The storm already changes the individual cloud tiles. A second full-sky density override fills their gaps.
        modifier.CloudDensity.Weight=storm>Math.Max(air.Sky,winter) ? sky*.16f : sky;
        modifier.FogColor.Weight=Math.Max(sky*.70f,haze*.9f);
        modifier.FogBrightness.Weight=sky*.8f;
        modifier.FogMin.Weight=haze;
        // AmbientManager squares the fog-density weight before blending it.
        modifier.FogDensity.Weight=MathF.Sqrt(haze)*.93f;
        if (!modifiers.ContainsKey(Key)) modifiers.InsertBefore("serverambient",Key,modifier);
    }
    public void Clear()
    {
        cloudFields=[]; storms=[]; sky=haze=0;
        api.Ambient.CurrentModifiers.Remove(Key);
    }
    public void Dispose()
    {
        Clear();
        api.Event.OnGetWindSpeed-=StormWind;
        patches.UnpatchAll(patches.Id);
    }
}
