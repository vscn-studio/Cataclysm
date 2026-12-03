using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Cataclysm;

public sealed class ClientPreferences
{
    public bool LowEffects { get; set; }
    public float CameraShake { get; set; }=.55f;
    public float Volume { get; set; }=.65f;
}

public sealed class DisasterClient : IDisposable
{
    readonly ICoreClientAPI api;
    readonly ClientPreferences options;
    readonly VolcanicAtmosphere atmosphere;
    readonly EruptionFlashes flashes;
    readonly FallingTrunks trunks;
    readonly AshColumnRenderer columns;
    readonly Dictionary<int,ItemStack> debris=[];
    readonly Dictionary<int,long> lastMarks=[];
    readonly long listener;
    readonly List<(int Id,long Due,string Sound,Vec3d At,float Volume,float Range,float Shake)> arrivals=[];
    ILoadedSound? ashWind;
    VolcanicParticles? particles;
    volatile DisasterSnapshot snapshot=new();
    int ticks;
    public DisasterClient(ICoreClientAPI api)
    {
        this.api=api;
        options=api.LoadModConfig<ClientPreferences>("cataclysm-client.json") ?? new();
        api.StoreModConfig(options,"cataclysm-client.json");
        atmosphere=new(api);
        flashes=new(api);
        trunks=new(api);
        columns=new(api,flashes);
        listener=api.Event.RegisterGameTickListener(Tick,200);
        api.Event.OnGetClimate+=Climate;
    }
    public void Receive(DisasterSnapshot packet)
    {
        packet.Events.RemoveAll(v=>!Catalog.Contains((Hazard)v.Kind) || v.Radius<=0);
        snapshot=packet;
    }
    static float Cooling(IReadOnlyList<DisasterView> events,Column c,double day)
    {
        float cold=0;
        foreach (var v in events)
            if ((Hazard)v.Kind==Hazard.VolcanicWinter)
                cold=Math.Max(cold,Dynamics.WinterCooling(new(v.SourceX,v.SourceZ),v.Radius,v.Onset,v.Recede,v.End,day,c));
        return cold;
    }
    void Climate(ref ClimateCondition climate,BlockPos pos,EnumGetClimateMode mode,double totalDays)
    {
        var packet=snapshot;
        var events=packet.Events;
        if (mode==EnumGetClimateMode.WorldGenValues || pos.dimension!=0 || api.World.Calendar==null || events.Count==0) return;
        if (packet.ProtectClaims && api.World.Claims.Get(pos) is {Length: >0}) return;
        double day=mode==EnumGetClimateMode.NowValues ? packet.ServerDay : totalDays;
        var at=new Column(pos.X,pos.Z);
        float heat=0;
        foreach (var v in events)
            if ((Hazard)v.Kind==Hazard.Eruption) heat=Math.Max(heat,(float)EruptionProfile.VentHeat(v,at,pos.Y,day));
        climate.Temperature+=heat-Cooling(events,at,day);
    }
    void Wind(float level)
    {
        float vol=Math.Clamp(options.Volume,0,1)*level*.48f;
        if (vol<.011f) { ashWind?.Stop(); ashWind?.Dispose(); ashWind=null; return; }
        if (ashWind==null)
        {
            ashWind=api.World.LoadSound(new SoundParams(new AssetLocation("game:sounds/weather/wind-leafless.ogg")){
                ShouldLoop=true,RelativePosition=true,Position=new(),DisposeOnFinish=false,SoundType=EnumSoundType.Weather,Volume=vol,Pitch=.86f });
            ashWind?.Start();
        }
        else ashWind.SetVolume(vol);
    }
    void Sound(string path,Vec3d at,float volume,float range)=>
        api.World.PlaySoundAt(new AssetLocation("game:sounds/"+path),at.X,at.Y,at.Z,null,EnumSoundType.Weather,
            1f,range,Math.Clamp(options.Volume,0,1)*volume);
    void Tick(float dt)
    {
        ticks++;
        var player=api.World.Player?.Entity;
        var packet=snapshot;
        var events=packet.Events;
        trunks.Retain(player?.Pos.Dimension==0 ? events : []);
        if (player?.Pos.Dimension!=0 || api.World.Calendar==null || events.Count==0)
        {
            atmosphere.Clear(); columns.Update([],options.LowEffects,0,0); Wind(0); flashes.Retain([]); lastMarks.Clear(); arrivals.Clear(); return;
        }
        double day=packet.ServerDay;
        columns.Update(events,options.LowEffects,day,packet.ServerTimeMs);
        var eye=player.CameraPos.AsBlockPos;
        var here=new Column(eye.X,eye.Z);
        bool sheltered=api.World.BlockAccessor.GetRainMapHeightAt(eye.X,eye.Z)>=eye.Y;
        var fields=events.Where(v=>(Hazard)v.Kind is Hazard.Eruption or Hazard.Ashfall && v.End>day)
            .Select(v=>new VolcanicAir(v,day)).ToArray();
        AshExposure air=default;
        VolcanicAir? overhead=null;
        foreach (var field in fields)
        {
            var sample=field.At(eye.X,eye.Z);
            if (sample.Fallout>air.Fallout) overhead=field;
            air=air.Union(sample);
        }
        foreach (var v in events)
            if ((Hazard)v.Kind==Hazard.PyroclasticFlow && day>=v.Onset && day<v.Recede &&
                v.Marks.Any(m=>m.Kind==TraceKind.GroundCloud && day-m.Day<.003 && Math.Abs(eye.Y-m.Y)<8 && here.DistanceSq(m.X,m.Z)<64))
                air=air.Union(new(.82f,.99f,0));
        float storm=0, gusts=0;
        var skies=events.Where(v=>(Hazard)v.Kind==Hazard.ViolentTornado)
            .Select(v=>new TornadoSky(v,day,packet.ServerTimeMs*.001)).ToArray();
        foreach (var sky in skies)
        {
            var v=sky.View;
            var wind=sky.Wind;
            double distance=Math.Sqrt(wind.Center.DistanceSq(eye.X,eye.Z));
            float strength=sky.Strength;
            storm=Math.Max(storm,strength*(float)Math.Clamp((12-distance/wind.WindRadius)/7,0,1));
            gusts=Math.Max(gusts,strength*(float)Math.Clamp(1-distance/(wind.WindRadius*6),0,1));
            // The local client runs the player's movement physics. Items and animals run on the server.
            if (day>=v.Onset && day<v.Recede && api.World.Player!.WorldData.CurrentGameMode==EnumGameMode.Survival && player.MountedOn==null)
            {
                var form=VortexForm.At(wind,Tornado.CloudY(api,v.Y)-v.Y,v.Seed,v.Heading,packet.ServerTimeMs*.001);
                wind.Lift(api.World,player.Pos,v.Y,form,player.EntityId,.70,packet.ProtectClaims,dt);
            }
        }
        atmosphere.Update(fields,air with {Haze=air.Haze*(sheltered ? .22f : 1)},Cooling(events,here,day)/12,skies,storm,dt);
        Wind(Math.Max(gusts,air.Haze)*(sheltered ? .22f : 1));
        flashes.Retain(events);
        long now=api.World.ElapsedMilliseconds;
        for (int i=arrivals.Count-1;i>=0;i--)
        {
            var cue=arrivals[i];
            if (events.Any(v=>v.Id==cue.Id && day<v.Recede))
            {
                if (now<cue.Due) continue;
                if (cue.Sound.Length>0) Sound(cue.Sound,cue.At,cue.Volume*(sheltered ? .43f : 1),cue.Range);
                if (cue.Shake>0) api.World.AddCameraShake(cue.Shake*Math.Clamp(options.CameraShake,0,1));
            }
            arrivals.RemoveAt(i);
        }
        foreach (int id in lastMarks.Keys.Where(id=>!events.Any(v=>v.Id==id)).ToArray()) lastMarks.Remove(id);
        if (particles==null)
        {
            var fire=api.World.GetBlock(new AssetLocation("game:fire"));
            var lava=api.World.GetBlock(new AssetLocation(DisasterEffects.Melt));
            if (fire?.ParticleProperties is not {Length: >=3} || lava?.ParticleProperties is not {Length: >0}) return;
            particles=new(api,fire,lava);
        }
        bool low=options.LowEffects, draw=!low || ticks%2==0;
        particles.Begin(low);
        if (draw) DrawBurningFuel(events,eye,packet.ServerTimeMs,day,low);
        foreach (var v in events)
        {
            if (day>=v.End) continue;
            double distance=Math.Sqrt(here.DistanceSq(v.SourceX,v.SourceZ));
            var kind=(Hazard)v.Kind;
            if (kind==Hazard.Eruption)
            {
                var profile=EruptionProfile.At(v,day);
                if (draw) particles.Vent(v,profile,distance,low,ticks);
                if (day<v.Recede) Rumble(v,distance,profile.Stage==EruptionStage.Unrest ? 47 : profile.Stage==EruptionStage.Blast ? 13 : 24,sheltered);
            }
            if (day>=v.Recede) continue;
            if (kind==Hazard.VolcanicQuake)
            {
                Rumble(v,distance,22,sheltered);
                if (draw && distance<150 && ticks%5==0) particles.Vapor(v.SourceX+.5,v.Y+1,v.SourceZ+.5,1);
            }
            if (kind==Hazard.VolcanicBombs && draw && distance<220)
                foreach (long id in v.Bombs)
                    if (api.World.GetEntityById(id) is {} stone) particles.Trail(stone.Pos.XYZ,v.BombSizes.GetValueOrDefault(id,1));
            long last=lastMarks.GetValueOrDefault(v.Id);
            if (v.Marks.Count==0) continue;
            foreach (var m in v.Marks.Where(m=>m.Kind==TraceKind.FallingTrunk && m.IsNew(last,packet.ServerTimeMs,950)))
                trunks.Add(v,m,packet.ServerTimeMs);
            // Critical pulses share a packet with several terrain marks and run even at low detail.
            foreach (var m in v.Marks.Where(m=>m.IsNew(last,packet.ServerTimeMs,5000) && m.Kind is TraceKind.Burst or TraceKind.Lightning))
                Pulse(v,m,player.CameraPos,now,low);
            foreach (var m in v.Marks.Where(m=>m.IsNew(last,packet.ServerTimeMs,8000) && m.Kind is not (TraceKind.Burst or TraceKind.Lightning or TraceKind.Ignition or TraceKind.FallingTrunk))
                .TakeLast(low ? 4 : 10))
            {
                if (here.DistanceSq(m.X,m.Z)>Math.Pow(m.Kind==TraceKind.GroundCloud ? 330 : 170,2) || Math.Abs(eye.Y-m.Y)>150) continue;
                DrawMark(v,m,low,sheltered,day);
            }
            lastMarks[v.Id]=Math.Max(last,v.Marks[^1].Sequence);
        }
        if (draw && overhead!=null && !sheltered) particles.Fallout(overhead,eye,air.Fallout,low);
    }
    void DrawBurningFuel(IReadOnlyList<DisasterView> events,BlockPos eye,long serverTime,double day,bool low)
    {
        int remaining=low ? 3 : 6;
        var blocks=api.World.BlockAccessor;
        foreach (var e in events)
        {
            if (day<e.Onset || day>=e.Recede) continue;
            for (int i=e.Marks.Count-1;i>=0;i--)
            {
                var m=e.Marks[i];
                if (m.Kind!=TraceKind.Ignition || !m.IsNew(0,serverTime,16000)) continue;
                if (eye.DistanceSqTo(m.X,m.Y,m.Z)>110*110) continue;
                var fire=new BlockPos(m.X,m.Y,m.Z,0);
                if (blocks.GetBlock(fire).BlockMaterial!=EnumBlockMaterial.Fire) continue;
                if (blocks.GetBlockEntity(fire)?.GetBehavior<BEBehaviorBurning>() is not {IsBurning:true, FuelPos: {} fuel}) continue;
                particles!.BurningFuel(fire,fuel,low);
                if (--remaining==0) return;
            }
        }
    }
    void Rumble(DisasterView v,double distance,int period,bool sheltered)
    {
        if ((ticks+v.Id)%period!=0 || distance>360) return;
        Sound("weather/lowgrumble",new(v.SourceX+.5,v.Y,v.SourceZ+.5),sheltered ? .32f : .77f,400);
        float shake=(float)Math.Max(0,1-distance/145)*.15f*Math.Clamp(options.CameraShake,0,1);
        if (shake>0) api.World.AddCameraShake(shake);
    }
    void Pulse(DisasterView v,EffectMark m,Vec3d eye,long now,bool low)
    {
        var at=new Vec3d(m.X+.5,m.Y+.5,m.Z+.5);
        double distance=eye.DistanceTo(at);
        bool tornado=(Hazard)v.Kind==Hazard.ViolentTornado;
        float range=tornado ? Tornado.SightRange : EruptionProfile.SightRange(v.Radius);
        if (distance>range) return;
        bool bolt=m.Kind==TraceKind.Lightning;
        int seed=Dynamics.Hash(v.Seed,m.X^m.Y,m.Z);
        flashes.Add(v.Id,m,seed,tornado ? 78 : 32+v.Pressure*22,tornado);
        if (!bolt && distance<330) particles!.Burst(m,low);
        string sound=bolt ? distance<200 ? "weather/lightning-near" : "weather/lightning-distant" : "effect/largeexplosion";
        arrivals.Add((v.Id,now+(long)(distance/320*1000),sound,at,bolt ? .80f : .95f,range,0));
        if (!bolt && distance<210) arrivals.Add((v.Id,now+170+(long)(distance/210*1000),"",at,0,range,(float)(1-distance/210)*.38f));
    }
    void DrawMark(DisasterView v,EffectMark m,bool low,bool sheltered,double day)
    {
        var at=new Vec3d(m.X+.5,m.Y+.65,m.Z+.5);
        switch (m.Kind)
        {
            case TraceKind.WindDebris:
                if (m.BlockId<=0) break;
                var wind=Tornado.At(v,day);
                double dx=at.X-wind.X, dz=at.Z-wind.Z, r=Math.Max(1,Math.Sqrt(dx*dx+dz*dz));
                if (!debris.TryGetValue(m.BlockId,out var fragment)) debris[m.BlockId]=fragment=new(api.World.GetBlock(m.BlockId));
                api.World.SpawnCubeParticles(at,fragment,.7f,low ? 4 : 12,1,null,new((float)(-3*dz/r),4,(float)(3*dx/r)));
                break;
            case TraceKind.SteamBlast:
                for (int i=0;i<(low ? 3 : 7);i++)
                    particles!.Vapor(at.X,at.Y+1.8*i,at.Z,4+.55*i);
                if (m.BlockId>0) api.World.SpawnCubeParticles(at,new ItemStack(api.World.GetBlock(m.BlockId)),1.4f,low ? 5 : 14,1.4f);
                Sound("sizzle",at,sheltered ? .32f : .85f,100);
                break;
            case TraceKind.Embers: particles!.Embers(at,low); break;
            case TraceKind.Melt:
                particles!.Trail(at,1);
                if (m==v.Marks[^1] && ticks%4==0) Sound("environment/lava",at,sheltered ? .12f : .24f,42);
                break;
            case TraceKind.GroundCloud: case TraceKind.Mud:
                particles!.Current(m,v,m.Kind==TraceKind.Mud);
                if (m==v.Marks[^1] && ticks%8==0) Sound("effect/rockslide",at,sheltered ? .22f : .50f,110);
                break;
            case TraceKind.WaterAsh: particles!.SurfaceAsh(m); break;
            case TraceKind.Fissure: case TraceKind.Gas: case TraceKind.Steam:
                particles!.Vapor(at.X,at.Y,at.Z,m.Kind==TraceKind.Steam ? 4 : 1.7);
                if (m==v.Marks[^1] && m.Kind!=TraceKind.Gas) Sound(m.Kind==TraceKind.Steam ? "sizzle" : "effect/rockslide",at,sheltered ? .24f : .5f,62);
                break;
            case TraceKind.Dust: case TraceKind.Fall:
                if (m.BlockId<=0) break;
                if (!debris.TryGetValue(m.BlockId,out var stack)) debris[m.BlockId]=stack=new ItemStack(api.World.GetBlock(m.BlockId));
                api.World.SpawnCubeParticles(at,stack,.6f,m.Kind==TraceKind.Fall ? low ? 5 : 12 : 3,.75f);
                if (m.Kind==TraceKind.Fall && m==v.Marks[^1]) Sound("effect/rockslide",at,sheltered ? .2f : .55f,70);
                break;
        }
    }
    public void Dispose()
    {
        api.Event.UnregisterGameTickListener(listener);
        api.Event.OnGetClimate-=Climate;
        Wind(0); columns.Dispose(); trunks.Dispose(); flashes.Dispose(); atmosphere.Dispose();
    }
}
