using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Cataclysm;

public sealed partial class DisasterServer
{
    void Commands()
    {
        var args=api.ChatCommands.Parsers;
        var root=api.ChatCommands.Create("cataclysm").WithDescription("Survey volcanic terrain and manage disasters").RequiresPrivilege(Privilege.controlserver);
        TextCommandResult Help(TextCommandCallingArgs call)=>TextCommandResult.Success(T(call,"command-help"));
        root.HandleWith(Help);
        root.BeginSubCommand("help").WithDescription("Show terrain, event and volcano commands").HandleWith(Help);
        root.BeginSubCommand("list").WithDescription("List disaster IDs, names and codes").HandleWith(call=>
            TextCommandResult.Success(string.Join("\n",Catalog.All.Chunk(5).Select(group=>string.Join(", ",group.Select(d=>
                $"{(int)d.Id} {T(call,"hazard-"+d.Code)} [{d.Code}, {d.Tier}]"))))));
        root.BeginSubCommand("terrain").WithDescription("Survey a loaded surface and regional conditions").WithArgs(args.OptionalWorldPosition("position"))
            .HandleWith(call=>AtCommand(call,0,Survey));
        root.BeginSubCommand("info").WithDescription("Show a disaster and its field test").WithArgs(args.Word("disaster"))
            .HandleWith(call=>
            {
                var d=Catalog.Find((string)call[0]);
                if (d==null) return Error(call,"unknown-kind");
                return TextCommandResult.Success(T(call,"field-test",T(call,"hazard-"+d.Code),d.Code,d.Tier,
                    d.Id==Hazard.Ashfall ? Math.Max(config.MajorAshRadius/4,config.RadiusByTier[d.Tier-1]) : config.EventRadius(d.Id,d.Tier),
                    d.Warning*config.DurationMultiplier,d.Duration*config.DurationMultiplier,
                    T(call,"test-"+d.Code),(int)d.Id));
            });
        root.BeginSubCommand("locate").WithDescription("Find a generated volcano or a seed candidate")
            .WithArgs(args.Word("feature"),args.OptionalInt("radius"),args.OptionalWorldPosition("origin")).HandleWith(call=>AtCommand(call,2,Locate));
        foreach (string name in new[]{"start","trigger"})
            root.BeginSubCommand(name).WithDescription(name=="start" ? "Start with a warning" : "Trigger the active phase immediately")
                .WithArgs(args.Word("disaster"),args.OptionalWorldPosition("position")).HandleWith(call=>AtCommand(call,1,(a,c)=>StartCommand(a,c,name=="trigger")));
        root.BeginSubCommand("erupt").WithDescription("Trigger a normal or major eruption at a surface vent")
            .WithArgs(args.Word("normal|major"),args.OptionalWorldPosition("position")).HandleWith(call=>AtCommand(call,1,(a,c)=>
            {
                if (!land.Loaded(c)) return Error(a,"unloaded");
                string size=((string)a[0]).ToLowerInvariant();
                if (size is not ("normal" or "major")) return Error(a,"eruption-size");
                var e=Start(Catalog.Get(Hazard.Eruption),c,land.Read(c).Heading,null,eruptionPressure:size=="major" ? 1.95:1.28);
                if (e==null) return Error(a,"start-failed");
                Advance(e,Day); return TextCommandResult.Success(Describe(a,e));
            }));
        root.BeginSubCommand("stage").WithDescription("Jump a living eruption to field-test stage 1 through 5")
            .WithArgs(args.Int("event"),args.Int("stage")).HandleWith(call=>
            {
                if (!ready) return Error(call,"loading");
                var e=Instance((int)call[0]);
                double day=Day;
                if (e==null || day>=e.End) return Error(call,"unknown-id");
                int number=(int)call[1];
                if (e.Kind!=Hazard.Eruption || number is <1 or >5) return Error(call,"stage-usage");
                if (!land.Loaded(e.Origin)) return Error(call,"unloaded");
                var d=Catalog.Get(e.Kind);
                double k=config.DurationMultiplier;
                double offset=number switch { 1=>0,2=>d.Warning*.72,3=>d.Warning,
                    4=>d.Warning+d.Duration*.50,_=>d.Warning+d.Duration };
                e.Start=day-offset*k; e.Onset=day+(d.Warning-offset)*k;
                e.Recede=day+(d.Warning+d.Duration-offset)*k; e.End=e.Recede+d.Recovery*k;
                e.NextBurst=0; e.Marks.Clear();
                if (number is 3 or 4) Cascade(e,day);
                return TextCommandResult.Success(Describe(call,e)+FieldStatus(call,e));
            });
        root.BeginSubCommand("forecast").WithDescription("Inspect local conditions for natural onset and approaching events")
            .WithArgs(args.OptionalWorldPosition("position")).HandleWith(call=>AtCommand(call,0,(a,c)=>
            {
                if (!land.Loaded(c)) return Error(a,"unloaded");
                var site=land.Read(c);
                var r=state.Regions.GetValueOrDefault(Dynamics.RegionKey(site.VentAt ?? c)) ?? new();
                var eligible=Catalog.All.Where(d=>config.Enabled(d) && Dynamics.Eligible(d.Id,site,r)).Select(d=>d.Code);
                var signals=state.Events.Where(e=>e.Stage(Day) is Phase.Warning or Phase.Active &&
                    e.Origin.DistanceSq(c.X,c.Z)<=Math.Pow(ViewRange(e),2)).Select(e=>Describe(a,e));
                return TextCommandResult.Success(T(a,"forecast",Position(c,site.Y),string.Join(", ",eligible.DefaultIfEmpty("—")))+"\n"+string.Join("\n",signals));
            }));
        root.BeginSubCommand("history").WithDescription("Show recent events including completed chains").WithArgs(args.OptionalInt("count")).HandleWith(call=>
        {
            if (!ready) return Error(call,"loading");
            int count=call.Parsers[0].IsMissing ? 10:(int)call[0];
            if (count is <1 or >50) return Error(call,"history-count");
            return TextCommandResult.Success(string.Join("\n",state.History.TakeLast(count).Reverse().Select(h=>
                T(call,"history-entry",h.Id,Catalog.Get(h.Kind).Code,h.Root,h.Day.ToString("0.000"),Position(h.Origin,land.Loaded(h.Origin) ? land.Surface(h.Origin):null))).DefaultIfEmpty("—")));
        });
        root.BeginSubCommand("status").WithDescription("Inspect all events or one instance").WithArgs(args.OptionalInt("event")).HandleWith(call=>
        {
            if (!ready) return Error(call,"loading");
            if (!call.Parsers[0].IsMissing)
            {
                var e=Instance((int)call[0]);
                return e==null ? Error(call,"unknown-id") : TextCommandResult.Success(Describe(call,e)+FieldStatus(call,e));
            }
            return TextCommandResult.Success(T(call,"status",state.Regions.Count,state.History.Count)+"\n"+string.Join("\n",state.Events.Select(e=>Describe(call,e))));
        });
        root.BeginSubCommand("advance").WithDescription("Advance one event by one phase").WithArgs(args.Int("event")).HandleWith(call=>
        {
            if (!ready) return Error(call,"loading");
            var e=Instance((int)call[0]);
            if (e==null || e.Stage(Day)==Phase.Finished) return Error(call,"unknown-id");
            Advance(e,Day);
            return TextCommandResult.Success(Describe(call,e));
        });
        root.BeginSubCommand("peak").WithDescription("Move a live event to its peak and evaluate the current terrain for secondary events")
            .WithArgs(args.Int("event")).HandleWith(call=>
        {
            if (!ready) return Error(call,"loading");
            var e=Instance((int)call[0]);
            double day=Day;
            if (e==null || day>=e.Recede) return Error(call,"unknown-id");
            if (!land.Loaded(e.Origin)) return Error(call,"unloaded");
            if (day<e.Onset) Advance(e,day);
            double shift=Math.Max(0,e.Onset+.85*(e.Recede-e.Onset)-day);
            e.Onset-=shift; e.Recede-=shift; e.End-=shift; e.Start=Math.Min(e.Start,e.Onset);
            Cascade(e,day);
            return TextCommandResult.Success(Describe(call,e)+"\n"+T(call,"children",string.Join(", ",state.Events.Where(child=>child.Id!=e.Id && child.Root==e.Root)
                .Select(child=>$"#{child.Id} {Catalog.Get(child.Kind).Code}").DefaultIfEmpty("—"))));
        });
        root.BeginSubCommand("stop").WithDescription("Stop an instance or its whole root chain").WithArgs(args.Int("event")).HandleWith(call=>
        {
            if (!ready) return Error(call,"loading");
            int id=(int)call[0];
            var chain=state.Events.Where(e=>e.Id==id || e.Root==id).ToArray();
            if (chain.Length==0) return Error(call,"unknown-id");
            foreach (var e in chain) { e.Onset=Math.Min(e.Onset,Day); e.Recede=Math.Min(e.Recede,Day); e.End=Day; }
            return TextCommandResult.Success(T(call,"stopped",id));
        });
    }
    static string T(TextCommandCallingArgs call,string key,params object[] args)=>
        Lang.GetL((call.Caller.Player as IServerPlayer)?.LanguageCode ?? call.LanguageCode ?? "en","cataclysm:"+key,args);
    static TextCommandResult Error(TextCommandCallingArgs call,string key,params object[] args)=>TextCommandResult.Error(T(call,key,args));
    TextCommandResult AtCommand(TextCommandCallingArgs call,int index,System.Func<TextCommandCallingArgs,Column,TextCommandResult> action)
    {
        if (!ready) return Error(call,"loading");
        if (call.Caller.Player?.Entity.Pos.Dimension is int dim && dim!=0) return Error(call,"overworld");
        var pos=index>=0 && !call.Parsers[index].IsMissing ? (Vec3d)call[index] :
            call.Caller.Player?.Entity.Pos.XYZ ?? api.World.DefaultSpawnPosition.XYZ;
        if (!double.IsFinite(pos.X) || !double.IsFinite(pos.Z) || pos.X<0 || pos.Z<0 ||
            pos.X>=api.World.BlockAccessor.MapSizeX || pos.Z>=api.World.BlockAccessor.MapSizeZ) return Error(call,"outside");
        return action(call,new((int)pos.X,(int)pos.Z));
    }
    string Position(Column c,int? y)
    {
        var spawn=api.World.DefaultSpawnPosition.AsBlockPos;
        return $"{c.X-spawn.X} {y?.ToString() ?? "?"} {c.Z-spawn.Z}";
    }
    string Describe(TextCommandCallingArgs call,Episode e)
    {
        double day=Day;
        var stage=e.Stage(day);
        double next=stage switch { Phase.Warning=>e.Onset,Phase.Active=>e.Recede,_=>e.End };
        return T(call,"event-detail",e.Id,Catalog.Get(e.Kind).Code,T(call,"stage-"+stage.ToString().ToLowerInvariant()),
            Position(e.Kind==Hazard.ViolentTornado ? Tornado.At(e,day).Center : e.Origin,e.TornadoGroundY ?? e.GroundY),
            e.Radius,e.Root,Math.Max(0,next-day).ToString("0.000"),e.Severity());
    }
    string FieldStatus(TextCommandCallingArgs call,Episode e)
    {
        string? detail=e.Kind switch
        {
            Hazard.ViolentTornado=>T(call,"status-tornado",T(call,DirectionKey(Math.Cos(e.Heading),Math.Sin(e.Heading))),e.Displaced),
            Hazard.Eruption=>T(call,"status-eruption",e.EruptionPressure,e.Children.Count,
                T(call,"volcano-stage-"+(1+(int)EruptionProfile.At(View(e),Day).Stage)),AshRange(e),T(call,DirectionKey(Math.Cos(e.Heading),Math.Sin(e.Heading)))),
            Hazard.LavaFlow when e.CraterLake is LavaLake lake=>T(call,"status-lake",lake.Level),
            Hazard.LavaFlow or Hazard.PyroclasticFlow or Hazard.GasLeak or Hazard.Lahar=>T(call,"status-flow",e.Reached.Count,
                e.SlideHead is Column head ? Position(head,land.Loaded(head) ? land.Ground(head):null) : "—"),
            Hazard.Ashfall=>T(call,"status-ash",T(call,DirectionKey(Math.Cos(e.Heading),Math.Sin(e.Heading))),e.Radius),
            Hazard.VolcanicBombs=>T(call,"status-flight",e.Launched,e.Bombs.Count),
            Hazard.VolcanicWinter=>T(call,"status-winter",-12),
            Hazard.Caldera=>T(call,"status-caldera",e.Displaced),
            _=>null
        };
        return detail==null ? "" : "\n"+detail;
    }
    internal static void Advance(Episode e,double day)
    {
        switch (e.Stage(day))
        {
            case Phase.Warning:
                double delta=e.Onset-day;
                e.Onset=day; e.Recede-=delta; e.End-=delta;
                break;
            case Phase.Active: e.End-=e.Recede-day; e.Recede=day; break;
            case Phase.Recovery: e.End=day; break;
        }
    }
    TextCommandResult StartCommand(TextCommandCallingArgs call,Column c,bool immediate)
    {
        var d=Catalog.Find((string)call[0]);
        if (d==null) return Error(call,"unknown-kind");
        if (!land.Loaded(c)) return Error(call,"unloaded");
        var s=land.Read(c);
        var born=Start(d,c,s.Heading,null);
        if (born==null) return Error(call,"start-failed");
        if (immediate) Advance(born,Day);
        return TextCommandResult.Success(Describe(call,born));
    }
    TextCommandResult Survey(TextCommandCallingArgs call,Column c)
    {
        if (!land.Loaded(c)) return Error(call,"unloaded");
        var site=land.Read(c);
        int ground=land.Ground(c);
        var region=state.Regions.GetValueOrDefault(Dynamics.RegionKey(site.VentAt ?? c)) ?? new();
        string vent=site.VentAt is Column v ? Position(v,Volcanoes.SummitHeight(api,v)) : "—";
        return TextCommandResult.Success(T(call,"survey",Position(c,ground),site.Slope,vent,
            region.Pressure,site.Temperature,land.CrossSection(c,32)));
    }
    TextCommandResult Locate(TextCommandCallingArgs call,Column c)
    {
        if (((string)call[0]).ToLowerInvariant() is not ("volcano" or "vent")) return Error(call,"unknown-feature");
        int radius=call.Parsers[1].IsMissing ? 4096 : (int)call[1];
        if (radius<1 || radius>8192) return Error(call,"radius",8192);
        return LocateVolcano(call,c,radius);
    }
    string Located(TextCommandCallingArgs call,Column from,Column target,string label,int? height=null)
    {
        int? y=height ?? (land.Loaded(target) ? land.Surface(target) : (int?)null);
        return T(call,"located",T(call,label),Position(target,y),(int)Math.Sqrt(from.DistanceSq(target.X,target.Z)));
    }
    TextCommandResult LocateVolcano(TextCommandCallingArgs call,Column from,int radius)
    {
        RecordVolcanoes();
        var blocks=api.World.BlockAccessor;
        bool InRange(Column p)=>p.X>=0 && p.Z>=0 && p.X<blocks.MapSizeX && p.Z<blocks.MapSizeZ && from.DistanceSq(p.X,p.Z)<=(long)radius*radius;
        bool generating=config.GenerateVolcanoes && api.WorldManager.SaveGame.WorldType=="standard";
        List<Column> candidates=[];
        var here=Volcanoes.GeneratedVent(api,from);
        if (here is Column localVent && Volcanoes.SummitHeight(api,localVent) is int localHeight) RecordSummit(localVent,localHeight);
        for (int z=Dynamics.Grid(from.Z-radius,512);z<=Dynamics.Grid(from.Z+radius,512);z++)
        for (int x=Dynamics.Grid(from.X-radius,512);x<=Dynamics.Grid(from.X+radius,512);x++)
        {
            if (Volcanoes.Center(api.World.Seed,new(x*512,z*512)) is not Column vent || !InRange(vent)) continue;
            if (blocks.GetMapChunkAtBlockPos(new BlockPos(vent.X,0,vent.Z,0))!=null)
            {
                if (Volcanoes.SummitHeight(api,vent) is int height) RecordSummit(vent,height);
                else { state.ConfirmedVolcanoes.Remove(vent); state.SummitHeights.Remove(WorldState.SummitKey(vent)); }
            }
            else if (generating && !state.ConfirmedVolcanoes.Contains(vent)) candidates.Add(vent);
        }
        List<string> lines=[];
        void Nearest(IEnumerable<Column> points,string label)
        {
            foreach (var p in points.Where(InRange).OrderBy(p=>from.DistanceSq(p.X,p.Z)).Take(1))
            {
                int? y=null;
                if (label=="confirmed")
                {
                    if (land.Loaded(p)) { y=land.Ground(p); RecordSummit(p,y.Value); }
                    else if (state.SummitHeights.TryGetValue(WorldState.SummitKey(p),out int saved)) y=saved;
                }
                lines.Add(Located(call,from,p,label,y));
            }
        }
        var live=state.Events.Where(e=>e.Kind!=Hazard.ViolentTornado && e.Recede>Day && InRange(e.Origin))
            .OrderBy(e=>from.DistanceSq(e.Origin.X,e.Origin.Z)).ThenBy(e=>e.Id).FirstOrDefault();
        if (live!=null) lines.Add(T(call,"active-vent",Describe(call,live)));
        Nearest(state.ConfirmedVolcanoes,"confirmed");
        Nearest(candidates,"candidate");
        return lines.Count>0 ? TextCommandResult.Success(string.Join("\n",lines)) : Error(call,"no-volcano",radius);
    }
}
