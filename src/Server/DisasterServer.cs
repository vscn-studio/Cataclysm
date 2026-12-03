using System.Text.Json;
using Vintagestory.API.Common.Entities;
using System.Collections.Concurrent;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Cataclysm;

public sealed partial class DisasterServer : IDisposable
{
    const string SaveKey="cataclysm:simulation-v1";
    readonly ICoreServerAPI api;
    readonly CataclysmConfig config;
    readonly IServerNetworkChannel channel;
    WorldState state=new();
    Landscape land=null!;
    DisasterEffects effects=null!;
    int legacyCursor;
    LegacyBlocks legacy=null!;
    readonly ConcurrentQueue<Cell> generatedVents=new();
    void RecordVolcanoes()
    {
        while (generatedVents.TryDequeue(out var vent)) RecordSummit(new(vent.X,vent.Z),vent.Y);
    }
    void RecordSummit(Column center,int height)
    {
        state.ConfirmedVolcanoes.Add(center);
        state.SummitHeights[WorldState.SummitKey(center)]=height;
    }
    int ticks, rotation;
    long listener, windListener;
    bool ready;
    double Day=>api.World.Calendar.TotalDays;
    public DisasterServer(ICoreServerAPI api,CataclysmConfig config,IServerNetworkChannel channel)
    {
        this.api=api; this.config=config; this.channel=channel;
        api.Event.SaveGameLoaded+=Load;
        api.Event.GameWorldSave+=Save;
        api.Event.ServerRunPhase(EnumServerRunPhase.Shutdown, Save);
        api.Event.PlayerNowPlaying+=PlayerEntered;
        api.Event.DidPlaceBlock+=Placed;
        api.Event.DidBreakBlock+=Broken;
        api.Event.OnEntityDespawn+=BombLanded;
        if (config.GenerateVolcanoes) Volcanoes.Register(api,generatedVents.Enqueue);
        Commands();
    }
    void Load()
    {
        legacy=new(api);
        legacy.Start();
        var bytes=api.WorldManager.SaveGame.GetData(SaveKey);
        if (bytes!=null)
        {
            state=JsonSerializer.Deserialize<WorldState>(bytes,saveOptions) ?? throw new InvalidDataException(SaveKey);
            if (state.Version==1) Migrate();
            else if (state.Version!=2) throw new InvalidDataException("Unsupported Cataclysm save version "+state.Version);
            RetireAshLayers(state);
        }
        state.Version=2;
        land=new(api); effects=new(api,land,config);
        api.Event.OnGetClimate+=Climate;
        api.Event.ChunkColumnLoaded+=effects.QueueOldCrater;
        ready=true;
        listener=api.Event.RegisterGameTickListener(Tick,1000);
        windListener=api.Event.RegisterGameTickListener(WindTick,100);
        api.Logger.Notification("Cataclysm loaded {0} disaster definitions and {1} saved events.",Catalog.All.Length,state.Events.Count);
    }
    internal static void RetireAshLayers(WorldState world)
    {
        foreach (var e in world.Events)
        {
            if (e.Kind is not (Hazard.Ashfall or Hazard.PyroclasticFlow)) continue;
            for (int i=e.Covers.Count-1;i>=0;i--)
            {
                var cover=e.Covers[i];
                if (cover.Layer!=BlockLayersAccess.Solid || !cover.Placed.StartsWith("game:gravel-basalt-land-",StringComparison.Ordinal)) continue;
                world.LegacyCovers.Add(cover);
                e.Covers.RemoveAt(i);
            }
        }
    }
    void Migrate()
    {
        var survivingRoots=state.History.Where(h=>Catalog.Contains(h.Kind)).Select(h=>h.Id)
            .Concat(state.Events.Where(e=>Catalog.Contains(e.Kind)).Select(e=>e.Id)).ToHashSet();
        foreach (var e in state.Events)
        {
            var covers=e.Covers.Select(v=>v with {Previous=legacy.Translate(v.Previous),Placed=legacy.Translate(v.Placed)})
                .Where(v=>v.Previous!=v.Placed).ToList();
            if (!Catalog.Contains(e.Kind)) { state.LegacyCovers.AddRange(covers); continue; }
            e.Covers=covers;
            if (!survivingRoots.Contains(e.Root)) e.Root=e.Id;
            e.Children.RemoveWhere(h=>!Catalog.Contains(h));
            e.Marks.Clear();
        }
        state.Events.RemoveAll(e=>!Catalog.Contains(e.Kind));
        state.History=state.History.Where(h=>Catalog.Contains(h.Kind))
            .Select(h=>survivingRoots.Contains(h.Root) ? h : h with {Root=h.Id}).ToList();
        foreach (var r in state.Regions.Values) r.Vent=null;
        api.Logger.Notification("Cataclysm migrated the volcano catalogue; {0} legacy covers await loaded terrain.",state.LegacyCovers.Count);
    }
    static readonly JsonSerializerOptions saveOptions=new(){IncludeFields=true};
    void Save()
    {
        if (!ready) return;
        RecordVolcanoes();
        api.WorldManager.SaveGame.StoreData(SaveKey,JsonSerializer.SerializeToUtf8Bytes(state,saveOptions));
    }
    void BombLanded(Entity entity,EntityDespawnData reason)
    {
        if (!ready || entity is not Vintagestory.GameContent.EntityThrownStone) return;
        var e=state.Events.Find(ev=>ev.Kind==Hazard.VolcanicBombs && ev.Bombs.Remove(entity.EntityId));
        if (e==null) return;
        if (!e.BombSizes.Remove(entity.EntityId,out int size))
            size=entity.WatchedAttributes.GetInt("cataclysm-bomb-size",1); // Flight launched by 0.4.2.
        if (reason.Reason!=EnumDespawnReason.Death || e.Stage(Day)!=Phase.Active) return;
        var p=entity.Pos.AsBlockPos;
        if (p.dimension==0 && e.Contains(new(p.X,p.Z))) e.Impacts.Enqueue(new(p.X,p.Y,p.Z,size));
    }
    void Placed(IServerPlayer p,int oldId,BlockSelection selection,ItemStack stack)=>Forget(selection.Position);
    void Broken(IServerPlayer p,int oldId,BlockSelection selection)=>Forget(selection.Position);
    void Forget(BlockPos pos)
    {
        if (!ready || pos.dimension!=0) return;
        var c=new Cell(pos.X,pos.Y,pos.Z);
        state.LegacyCovers.RemoveAll(v=>v.At==c);
        foreach (var e in state.Events)
        {
            if (!e.Contains(new(c.X,c.Z))) continue;
            e.Covers.RemoveAll(v=>v.At==c);
            e.Marks.RemoveAll(m=>m.X==c.X && m.Y==c.Y && m.Z==c.Z);
        }
    }
    Region RegionAt(Column p)
    {
        string key=Dynamics.RegionKey(p);
        if (!state.Regions.TryGetValue(key,out var r)) state.Regions[key]=r=new();
        return r;
    }
    static Column Location(IPlayer p)=>new(p.Entity.Pos.AsBlockPos.X,p.Entity.Pos.AsBlockPos.Z);
    internal Episode? Instance(int id)=>state.Events.Find(e=>e.Id==id);
    void Tick(float dt)
    {
        var online=api.World.AllOnlinePlayers.OfType<IServerPlayer>().Where(p=>p.Entity?.Pos.Dimension==0).ToArray();
        Simulate(online.Select(Location).ToArray(),online);
    }
    void WindTick(float dt)
    {
        double day=Day;
        foreach (var e in state.Events)
            if (e.Kind==Hazard.ViolentTornado && e.Stage(day)==Phase.Active) effects.LiftEntities(e,day,dt);
    }
    internal void Simulate(Column[] locations,IServerPlayer[] online)
    {
        double day=Day;
        ticks++; RecordVolcanoes();
        if (ticks%8==1)
        {
            foreach (var group in locations.GroupBy(Dynamics.RegionKey))
            {
                var c=group.ElementAt((ticks/8)%group.Count());
                if (!land.Loaded(c)) continue;
                var site=land.Read(c);
                if (config.NaturalEvents && Dynamics.StormWeather(site))
                    Schedule(RegionAt(c),site,c,day,storm:true);
                if (site.VentAt is not Column vent || !land.Loaded(vent)) continue;
                var r=RegionAt(vent);
                Dynamics.Observe(r,site,day);
                if (Volcanoes.SummitHeight(api,vent) is int height) RecordSummit(vent,height);
                if (config.NaturalEvents) Schedule(r,site,vent,day);
            }
        }
        var observed=state.Events.Where(e=>e.Kind==Hazard.Eruption && e.End>day &&
            locations.Any(p=>e.Origin.DistanceSq(p.X,p.Z)<=Math.Pow(Math.Max(256,config.PlayerActivityRadius*2),2)) &&
            land.Loaded(e.Origin)).Select(e=>e.Origin).Distinct().ToArray();
        effects.Begin(locations,observed);
        effects.Recover(state.LegacyCovers,ref legacyCursor,24);
        var active=state.Events.ToArray();
        if (ticks%8==0 && locations.Length>0)
        foreach (var group in active.Where(e=>e.Kind is Hazard.Eruption or Hazard.Ashfall && day<e.Recede).GroupBy(e=>e.Origin))
        {
            var first=group.First();
            if (!land.Loaded(first.Origin)) continue;
            var wind=api.World.BlockAccessor.GetWindSpeedAt(new BlockPos(first.Origin.X,first.GroundY+8,first.Origin.Z,0));
            if (wind.X*wind.X+wind.Z*wind.Z<=.0025) continue;
            double delta=Math.Atan2(wind.Z,wind.X)-first.Heading;
            double heading=first.Heading+.3*Math.Atan2(Math.Sin(delta),Math.Cos(delta));
            foreach (var member in group) member.Heading=heading;
        }
        for (int i=0;i<active.Length;i++)
        {
            var e=active[(i+rotation)%active.Length];
            var phase=e.Stage(day);
            if (phase==Phase.Finished || phase==Phase.Recovery)
            {
                if (phase==Phase.Recovery && ticks%12==0 && e.Kind==Hazard.Caldera && e.Displaced>0 && !e.LakeFilled &&
                    effects.Nearby(e.Origin) && land.Loaded(e.Origin))
                    effects.CollectCraterRain(e,day);
                effects.Recover(e,day);
                if (phase==Phase.Finished && e.Covers.Count==0) state.Events.Remove(e);
                continue;
            }
            if (!locations.Any(p=>e.Origin.DistanceSq(p.X,p.Z)<=Math.Pow(Math.Max(ViewRange(e),e.Radius+config.PlayerActivityRadius),2))) continue;
            if (e.Kind==Hazard.ViolentTornado)
            {
                var eye=Tornado.At(e,day).Center;
                if (land.Loaded(eye)) e.TornadoGroundY=land.StormSurface(eye);
            }
            if (e.Kind==Hazard.Eruption)
            {
                var profile=EruptionProfile.At(View(e),day);
                if (phase==Phase.Active) effects.Pulse(e,profile,day);
                if (profile.Stage is EruptionStage.Unrest or EruptionStage.Venting or EruptionStage.Blast && effects.Nearby(e.Origin) && land.Loaded(e.Origin))
                    effects.Fissure(e,profile,day);
            }
            if (phase==Phase.Active)
            {
                effects.Step(e,day,Math.Clamp(config.BlockWritesPerSecond/Math.Max(1,active.Length)/2,4,72));
                if (e.Kind!=Hazard.ViolentTornado && ticks%4==0 && (e.Kind==Hazard.Eruption || e.WetAsh.HasValue || effects.Nearby(e.Origin) && land.Loaded(e.Origin))) Cascade(e,day);
            }
        }
        effects.RestoreCraterSurfaces();
        effects.Commit();
        climateEvents=state.Events.Where(e=>e.Kind is Hazard.VolcanicWinter or Hazard.Eruption && e.End>day).Select(View).ToArray();
        if (config.ProtectClaims && climateEvents.Length>0)
            climateClaims=api.World.Claims.All.SelectMany(claim=>claim.Areas).Select(area=>area.Clone()).ToArray();
        rotation=(rotation+1)%Math.Max(1,active.Length);
        foreach (var p in online) Sync(p);
    }
    void Schedule(Region r,Site s,Column source,double day,bool storm=false)
    {
        if (day<(storm ? r.NextStormRoll : r.NextRoll) || state.Events.Count(e=>e.Recede>day)>=config.MaxActiveEvents) return;
        if (storm) r.NextStormRoll=day+.12;
        else r.NextRoll=day+.12;
        // Several player regions can observe the same vent.
        if (state.Events.Any(e=>e.Recede>day && (e.Contains(s.At) || Dynamics.RegionKey(e.Origin)==Dynamics.RegionKey(s.At)))) return;
        var eligible=Catalog.All.Where(d=>(d.Id==Hazard.ViolentTornado)==storm && config.Enabled(d) && r.Cooldowns.GetValueOrDefault(d.Id==Hazard.Eruption && r.Pressure>1.7 ? 4:d.Tier,double.MinValue)<=day
            && Dynamics.Eligible(d.Id,s,r)).ToArray();
        int roll=Dynamics.Hash(api.World.Seed^(int)(day*8),Dynamics.Grid(s.At.X,256),Dynamics.Grid(s.At.Z,256));
        if (eligible.Length==0 || roll%100>=14) return;
        var chosen=eligible[(roll/101)%eligible.Length];
        if ((chosen.Tier>=4 || chosen.Id==Hazard.Eruption && r.Pressure>1.7) && (roll/1009)%4!=0) return;
        var e=Start(chosen,source,s.Heading,null);
        if (e==null) return;
        r.Cooldowns[e.Severity()]=day+config.Cooldown(e.Severity(),api.World.Calendar.DaysPerMonth);
    }
    Episode? Start(Disaster d,Column c,double heading,Episode? parent,double? eruptionPressure=null)
    {
        if (!config.Enabled(d) || state.Events.Count(e=>e.Recede>Day)>=config.MaxActiveEvents) return null;
        bool sourceLoaded=land.Loaded(c);
        if (!sourceLoaded && (d.Id!=Hazard.Ashfall || parent==null)) return null;
        double pressure=d.Id==Hazard.Eruption ? eruptionPressure ?? Math.Max(.65,RegionAt(c).Pressure) : 0;
        int tier=pressure>1.7 ? 4:d.Tier;
        int radius=config.EventRadius(d.Id,tier);
        int id=state.NextId++;
        double k=config.DurationMultiplier, day=Day;
        var e=new Episode { Id=id,Root=parent?.Root ?? id,Kind=d.Id,Origin=c,
            GroundY=sourceLoaded ? land.Ground(c) : parent!.GroundY, Radius=radius,Tier=tier,EruptionPressure=pressure,
            Heading=heading,Seed=Dynamics.Hash(api.World.Seed,id,(int)d.Id),Start=day,Onset=day+d.Warning*k,
            Recede=day+(d.Warning+d.Duration)*k,End=day+(d.Warning+d.Duration+d.Recovery)*k };
        if (d.Id==Hazard.Eruption) e.AshRadius=AshRange(e);
        if (d.Id==Hazard.ViolentTornado) e.TornadoGroundY=land.StormSurface(c);
        if (d.Id==Hazard.Ashfall) e.Radius=parent!=null ? AshRange(parent) : Math.Max(radius,config.MajorAshRadius/4);
        state.Events.Add(e); state.History.Add(new(id,e.Root,e.Kind,c,day,e.Radius));
        if (state.History.Count>512)
        {
            var liveRoots=state.Events.Where(active=>active.Recede>day).Select(active=>active.Root).ToHashSet();
            int expired=state.History.FindIndex(h=>!liveRoots.Contains(h.Root));
            if (expired>=0) state.History.RemoveAt(expired);
        }
        return e;
    }
    void Cascade(Episode e,double day)
    {
        var r=RegionAt(e.Origin);
        if (e.Kind==Hazard.Eruption && e.EruptionPressure<=0) e.EruptionPressure=Math.Max(.65,r.Pressure);
        double progress=e.Progress(day);
        void Child(Hazard id,bool condition,bool immediate=false,Column? origin=null)
        {
            if (!condition || e.Children.Contains(id) || state.History.Any(h=>h.Root==e.Root && h.Kind==id)) return;
            var born=Start(Catalog.Get(id),origin ?? e.Origin,e.Heading,e);
            if (born!=null)
            {
                e.Children.Add(id);
                if (immediate) Advance(born,day);
            }
        }
        switch (e.Kind)
        {
            case Hazard.VolcanicQuake: Child(Hazard.Eruption,r.Pressure>.85 && progress>.6); break;
            case Hazard.Ashfall: Child(Hazard.Lahar,e.WetAsh.HasValue,true,e.WetAsh); break;
            case Hazard.Eruption:
                Child(Hazard.LavaFlow,progress>.12); Child(Hazard.Ashfall,progress>.08);
                Child(Hazard.GasLeak,progress>.08);
                Child(Hazard.VolcanicBombs,e.EruptionPressure>=1.2 || e.Seed%2==0,true);
                Child(Hazard.PyroclasticFlow,progress>.065 && (e.EruptionPressure>1.7 || land.Loaded(e.Origin) && land.Read(e.Origin).Slope>=4),true);
                Child(Hazard.Caldera,progress>.72 && e.EruptionPressure>1.45);
                Child(Hazard.VolcanicWinter,progress>.8 && e.EruptionPressure>1.7);
                if (progress>.89 && !e.Vented) { r.Pressure=Math.Max(0,r.Pressure-e.EruptionPressure*.82); e.Vented=true; }
                break;
        }
    }
    void Climate(ref ClimateCondition climate,BlockPos pos,EnumGetClimateMode mode,double totalDays)
    {
        if (pos.dimension!=0 || mode==EnumGetClimateMode.WorldGenValues || climateEvents.Length==0) return;
        if (config.ProtectClaims && climateClaims.Any(area=>area.Contains(pos))) return;
        double day=mode==EnumGetClimateMode.NowValues ? Day : totalDays;
        float cooling=0,heat=0;
        var c=new Column(pos.X,pos.Z);
        foreach (var e in climateEvents)
            if ((Hazard)e.Kind==Hazard.VolcanicWinter)
                cooling=Math.Max(cooling,Dynamics.WinterCooling(new(e.SourceX,e.SourceZ),e.Radius,e.Onset,e.Recede,e.End,day,c));
            else heat=Math.Max(heat,(float)EruptionProfile.VentHeat(e,c,pos.Y,day));
        climate.Temperature+=heat-cooling;
    }
    volatile DisasterView[] climateEvents=[];
    volatile Cuboidi[] climateClaims=[];
    public void Dispose()
    {
        // The final world save can occur after the engine disposes mod systems.
        if (ready) Save();
        legacy?.Dispose();
        api.Event.SaveGameLoaded-=Load; api.Event.GameWorldSave-=Save; api.Event.PlayerNowPlaying-=PlayerEntered;
        api.Event.DidPlaceBlock-=Placed; api.Event.DidBreakBlock-=Broken; api.Event.OnEntityDespawn-=BombLanded;
        if (ready)
        {
            api.Event.UnregisterGameTickListener(listener);
            api.Event.UnregisterGameTickListener(windListener);
            api.Event.OnGetClimate-=Climate;
            api.Event.ChunkColumnLoaded-=effects.QueueOldCrater;
        }
    }
}
