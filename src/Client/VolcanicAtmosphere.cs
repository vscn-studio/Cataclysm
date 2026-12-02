using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Cataclysm;

internal sealed class VolcanicAtmosphere : IDisposable
{
    const string Key="cataclysm-ash";
    readonly ICoreClientAPI api;
    readonly AmbientModifier modifier=new AmbientModifier().EnsurePopulated();
    readonly Harmony patches=new("cataclysm.volcanicclouds");
    static volatile VolcanicAir[] cloudFields=[];
    static volatile int tileSize=50;
    [ThreadStatic] static float tileAsh;
    float sky,haze;

    public VolcanicAtmosphere(ICoreClientAPI api)
    {
        this.api=api;
        // Both 1.23 cloud renderers sample these three values in sequence for each tile.
        void Hook(string method,string postfix)=>patches.Patch(AccessTools.Method(typeof(WeatherDataReaderPreLoad),method),
            postfix:new HarmonyMethod(typeof(VolcanicAtmosphere),postfix));
        Hook(nameof(WeatherDataReaderPreLoad.GetBlendedCloudThicknessAt),nameof(Thickness));
        Hook(nameof(WeatherDataReaderPreLoad.GetBlendedCloudBrightness),nameof(Brightness));
        Hook(nameof(WeatherDataReaderPreLoad.GetBlendedCloudOpaqueness),nameof(Opacity));
        modifier.CloudDensity.Value=.97f;
        modifier.CloudBrightness.Value=.28f;
        modifier.SceneBrightness.Value=.39f;
        modifier.FogBrightness.Value=.77f;
        modifier.FogColor.Value=[.51f,.45f,.37f];
        modifier.FogDensity.Value=.019f;
        modifier.FogMin.Value=.055f;
    }
    static void Thickness(int cloudTileX,int cloudTileZ,ref double __result)
    {
        tileAsh=0;
        foreach (var field in cloudFields)
            tileAsh=Math.Max(tileAsh,field.CloudAt((cloudTileX+.5)*tileSize,(cloudTileZ+.5)*tileSize));
        __result=Math.Max(__result,tileAsh*.98);
    }
    static void Brightness(ref double __result)=>__result*=1-.60*tileAsh;
    static void Opacity(ref double __result)=>__result=Math.Max(__result,.97*tileAsh);
    public void Update(VolcanicAir[] fields,AshExposure air,float winter,float dt)
    {
        cloudFields=fields;
        if (fields.Length>0 && api.ModLoader.GetModSystem<WeatherSystemClient>()?.cloudRenderer is {} renderer)
            tileSize=Math.Max(1,renderer.CloudTileSize);
        float blend=1-MathF.Exp(-2.2f*Math.Clamp(dt,0,1));
        sky+=(Math.Max(air.Sky,winter*.57f)-sky)*blend;
        haze+=(Math.Max(air.Haze,winter*.30f)-haze)*blend;
        var modifiers=api.Ambient.CurrentModifiers;
        if (Math.Max(sky,haze)<.002f) { modifiers.Remove(Key); return; }
        modifier.CloudBrightness.Weight=modifier.CloudDensity.Weight=modifier.SceneBrightness.Weight=sky;
        modifier.FogColor.Weight=Math.Max(sky*.70f,haze*.9f);
        modifier.FogBrightness.Weight=sky*.8f;
        modifier.FogMin.Weight=haze;
        // AmbientManager squares the fog-density weight before blending it.
        modifier.FogDensity.Weight=MathF.Sqrt(haze)*.93f;
        if (!modifiers.ContainsKey(Key)) modifiers.InsertBefore("serverambient",Key,modifier);
    }
    public void Clear()
    {
        cloudFields=[]; sky=haze=0;
        api.Ambient.CurrentModifiers.Remove(Key);
    }
    public void Dispose()
    {
        Clear();
        patches.UnpatchAll(patches.Id);
    }
}
