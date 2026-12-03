using System.Text.Json;
using System.Text.RegularExpressions;
using Cataclysm;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace CataclysmChecks;

public sealed partial class ServerChecks : ModSystem
{
    ICoreServerAPI api=null!;
    string dir="";
    int checks;
    void Check(bool ok,string description)
    {
        if (!ok) throw new InvalidDataException(description);
        checks++;
    }
    void Guard(Action work)
    {
        try { work(); }
        catch (Exception ex) { File.WriteAllText(Path.Combine(dir,"failure.txt"),ex.ToString()); api.Server.ShutDown(); }
    }
    void Finish(string name)
    {
        File.WriteAllText(Path.Combine(dir,name+".txt"),checks+" checks passed");
        api.Event.RegisterCallback(_=>api.Server.ShutDown(),300);
    }
    string Command(string input)
    {
        string result="";
        api.ChatCommands.ExecuteUnparsed("/cataclysm "+input,new(){Caller=Caller.FromConsole()},r=>result=r.StatusMessage ?? "");
        return result;
    }
    int Id(string result)=>int.Parse(Regex.Match(result,@"^#(\d+)").Groups[1].Value);
    Block Required(string code)=>api.World.GetBlock(new AssetLocation(code)) ?? throw new InvalidDataException(code);
    WorldState Saved()=>JsonSerializer.Deserialize<WorldState>(api.WorldManager.SaveGame.GetData("cataclysm:simulation-v1"))!;
    public override void StartServerSide(ICoreServerAPI api)
    {
        this.api=api;
        dir=GamePaths.DataPath;
        if (!File.Exists(Path.Combine(dir,"CATACLYSM-TEST-WORLD"))) return;
        api.Event.ServerRunPhase(EnumServerRunPhase.RunGame,()=>api.Event.RegisterCallback(_=>Guard(()=>
        {
            var spawn=api.World.DefaultSpawnPosition.AsBlockPos;
            Load(new(spawn.X,spawn.Z),1,()=>
            {
                if (File.Exists(Path.Combine(dir,"old-blocks.txt"))) { Upgrade(spawn); return; }
                if (api.WorldManager.SaveGame.GetData("cataclysmchecks:volcano-only")!=null) { Restart(); return; }
                Catalogue();
                FindMountain(spawn);
            });
        }),300));
    }
    void Load(Column c,int radius,Action run)
    {
        int cx=c.X/32,cz=c.Z/32;
        api.WorldManager.LoadChunkColumnPriority(cx-radius,cz-radius,cx+radius,cz+radius,new ChunkLoadOptions{KeepLoaded=true,
            OnLoaded=()=>api.Event.EnqueueMainThreadTask(()=>Guard(run),"volcano-test")});
    }
    void Catalogue()
    {
        CheckOldExposure();
        Check(CataclysmMod.Supported(new(1,23,7)) && !CataclysmMod.Supported(new(1,22,9)) && !CataclysmMod.Supported(new(1,24,0)),"Version family guard");
        Check(Catalog.All.Select(d=>(int)d.Id).SequenceEqual(new[]{10,11,34,35,36,37,38,39,40,41,61}),"Volcanic catalogue and violent tornado retain stable IDs");
        Check(!api.World.Blocks.Any(b=>b?.Code?.Domain=="cataclysm") && !api.World.Items.Any(i=>i?.Code?.Domain=="cataclysm"),"Zero registered items or blocks");
        Check(!api.World.GridRecipes.Any(r=>r.Output?.Code?.Domain=="cataclysm"),"Zero instrument recipes");
        Check(Command("list").Contains("violent-tornado") && Command("trigger 56").Contains("Unknown"),"Tornado available and retired IDs inaccessible");
        foreach (var entry in api.Assets.Get(new AssetLocation("cataclysm:config/legacyblocks.json")).ToObject<Dictionary<string,string>>())
            Check(Required(entry.Value).Code.ToString()==entry.Value,"Migration target "+entry.Value);
        foreach (var d in Catalog.All)
        {
            Check(Catalog.Find(d.Code)==d && Catalog.Get(d.Id)==d,"Round trip "+d.Code);
            Check(Command("info "+(int)d.Id).Contains(d.Code),"Field guide "+d.Code);
            string started=Command("trigger "+d.Code);
            Check(started.Contains("active"),started);
            Check(Command("stop "+Id(started)).Contains("stopped"),"Stops "+d.Code);
        }
        Check(Required("game:fire").ParticleProperties!.Length>=3 && Required(DisasterEffects.Melt).ParticleProperties!.Length>=2,"Lava and smoke particle templates");
        Check(Required("game:fire").ParticleProperties![2].Clone()!=Required("game:fire").ParticleProperties![2],"Deep particle template clone");
        Check(api.World.GetEntityType(new AssetLocation("game:thrownstone-basalt"))!=null && api.World.GetItem(new AssetLocation("game:stone-basalt"))!=null,"Vanilla projectile and stack");
        Check(Math.Abs(Dynamics.WinterCooling(new(10,10),64,0,1,2,.5,new(10,10))-12)<.01 &&
              Dynamics.WinterCooling(new(10,10),64,0,1,2,.5,new(75,10))==0 &&
              Math.Abs(Dynamics.WinterCooling(new(10,10),64,0,1,2,1.5,new(10,10))-6)<.01,"Winter local cooling and recovery");
    }
    void CheckOldExposure()
    {
        var survivor=new EntityPlayer();
        survivor.WatchedAttributes.SetDouble("cataclysm-last-inhaled",.5);
        survivor.WatchedAttributes.SetInt("cataclysm-air-dose",2);
        survivor.WatchedAttributes.SetFloat("cataclysm-inhaled-fraction",.4f);
        survivor.WatchedAttributes.SetString("other-mod-state","kept");
        DisasterServer.ClearLegacyExposure(survivor);
        Check(!survivor.WatchedAttributes.HasAttribute("cataclysm-last-inhaled") && !survivor.WatchedAttributes.HasAttribute("cataclysm-inhaled-fraction")
            && !survivor.WatchedAttributes.HasAttribute("cataclysm-air-dose"),"A partial smoke dose is cleaned even without an irritation flag");
        survivor.WatchedAttributes.SetDouble("cataclysm-irritation",1);
        survivor.Stats.Set("walkspeed","cataclysm-irritation",-.10f);
        survivor.Stats.Set("walkspeed","other-mod",.2f);
        DisasterServer.ClearLegacyExposure(survivor);
        DisasterServer.ClearLegacyExposure(survivor);
        Check(!survivor.WatchedAttributes.HasAttribute("cataclysm-irritation") && !survivor.Stats["walkspeed"].ValuesByKey.ContainsKey("cataclysm-irritation")
            && survivor.Stats["walkspeed"].ValuesByKey.ContainsKey("other-mod") && survivor.WatchedAttributes.GetString("other-mod-state")=="kept",
            "Rejoining cleans the old walking penalty and retains unrelated attributes and stats");
    }
    void FindMountain(BlockPos spawn)
    {
        var origin=new Column(spawn.X,spawn.Z);
        var sites=(from x in Enumerable.Range(-7,15) from z in Enumerable.Range(-7,15)
            let c=Volcanoes.Center(api.World.Seed,origin.Offset(x*512,z*512))
            where c.HasValue && c.Value.DistanceSq(spawn.X,spawn.Z)<4096*4096
            orderby c.Value.DistanceSq(spawn.X,spawn.Z) select c.Value).Take(14).ToArray();
        void Try(int i)
        {
            if (i>=sites.Length) throw new InvalidDataException("No generated vent among seed candidates");
            var c=sites[i];
            Load(c,2,()=>
            {
                if (!Volcanoes.SummitHeight(api,c).HasValue) { Try(i+1); return; }
                InspectMountain(spawn,c);
                Load(new(spawn.X,spawn.Z),2,()=>FluidFixture(spawn));
            });
        }
        Try(0);
    }
    void InspectMountain(BlockPos spawn,Column c)
    {
        var land=new Landscape(api);
        var geology=new VolcanicGeology(api.World);
        Check(Volcanoes.GeneratedVent(api,c)==c && Command("locate volcano 4096").Contains("Confirmed generated volcano"),"Confirmed generated vent");
        var rocks=new HashSet<string>();
        var ores=new HashSet<string>();
        int y=land.Ground(c);
        for (int z=-20;z<=20;z+=2)
        for (int x=-20;x<=20;x+=2)
        {
            var flank=c.Offset(x,z);
            int top=land.Ground(flank);
            for (int h=top;h>Math.Max(1,top-28);h--)
            {
                string path=land.Block(flank,h).Code.Path;
                if (path.StartsWith("ore-")) ores.Add(path);
                if (path.StartsWith("rock-")) rocks.Add(path);
            }
        }
        Check(new[]{"rock-basalt","rock-andesite","rock-tuff","rock-scoria"}.All(rocks.Contains),"Generated section contains four volcanic rocks: "+string.Join(",",rocks));
        Check(geology.Profile(c,c.X+130,c.Z,y,api.World.SeaLevel).Rise==0 && geology.Profile(c,c.X,c.Z,api.World.SeaLevel,api.World.SeaLevel).Rise==0,"Tapered toe and water gate");
        var profile=Enumerable.Range(0,8).Select(i=>geology.Profile(c,c.X+(int)(28*Math.Cos(i*Math.PI/4)),c.Z+(int)(28*Math.Sin(i*Math.PI/4)),180,100).Rise).ToArray();
        Check(profile.Distinct().Count()>=3,"Asymmetric flanks: "+string.Join(",",profile));
        string position=$" ={c.X} ={y} ={c.Z}";
        var section=Command("terrain"+position);
        Check(section.Contains("game:rock-") && section.Contains("32 blocks"),section);
        File.WriteAllText(Path.Combine(dir,"volcano.txt"),$"Seed {api.World.Seed}\nMap XYZ {c.X-spawn.X} {y} {c.Z-spawn.Z}\n{section}\nVolcanic rocks {string.Join(", ",rocks)}\nObserved ores {string.Join(", ",ores)}");
        CheckCraterSurface(c,geology);
        // Export the measured east-west section before any test touches the vent.
        using (var file=File.CreateText(Path.Combine(dir,"section.tsv")))
        {
            file.WriteLine("x\ty\tblock");
            for (int dx=-64;dx<=64;dx++)
            {
                var column=c.Offset(dx,0);
                for (int h=Math.Max(1,y-75);h<=Math.Min(api.World.BlockAccessor.MapSizeY-2,y+60);h++)
                {
                    var block=land.Block(column,h);
                    if (block.Id==0) block=land.Block(column,h,BlockLayersAccess.Fluid);
                    file.WriteLine($"{dx}\t{h}\t{block.Code.Path}");
                }
            }
        }
        var effects=new DisasterEffects(api,land,new());
        var lake=new Episode{Id=401,Kind=Hazard.LavaFlow,Origin=c,GroundY=y,Seed=342,Radius=72,Onset=0,Recede=1,End=2};
        for (int tick=0;tick<1200 && (tick==0 || lake.CraterLake!=null || lake.Reached.Count<2);tick++)
        { effects.Begin([c]); effects.Step(lake,.2,60); effects.Commit(); }
        Check(lake.Covers.Count>0 && lake.CraterLake==null && lake.Reached.Count>1,"Natural crater filled and reached outlet: "+lake.Covers.Count+" feeds, level "+lake.CraterLake?.Level+" bed "+land.CrossSection(c,4)+" above "+land.Block(c,y+1).Code+"/"+land.Block(c,y+1,BlockLayersAccess.Fluid).Code);
        int root=Id(Command("erupt major"+position));
        string children=Command("peak "+root);
        foreach (var d in Catalog.All.Where(d=>(int)d.Id is >=35 and <=41)) Check(children.Contains(d.Code),"Major cascade "+d.Code+" "+children);
        Check(Command("forecast"+position).Contains("volcanic-eruption"),"Local forecast");
        Check(Command("advance "+root).Contains("recovery") && Command("stop "+root).Contains("stopped"),"Phase and chain controls");
        CheckWeather(c,y,position);
    }
    void Restart()
    {
        var state=Saved();
        Check(state.Version==2 && state.Events.All(e=>Catalog.Contains(e.Kind)),"Reload v2 event store");
        Check(Command("status").Contains("volcanic-earthquake") && Command("history 50").Contains("caldera-collapse"),"Live instance and history survived restart");
        Check(state.Events.Any(e=>e.Kind==Hazard.ViolentTornado && e.TornadoGroundY.HasValue) &&
            Command("status").Contains("violent-tornado"),"Tornado position survives restart");
        var torn=JsonSerializer.Deserialize<Cell>(api.WorldManager.SaveGame.GetData("cataclysmchecks:torn-plot")!);
        var plot=new BlockPos(torn.X,torn.Y,torn.Z,0);
        var blocks=api.World.BlockAccessor;
        Check(blocks.GetBlock(plot).Code.Path=="soil-high-none" && blocks.GetBlockEntity(plot)==null && blocks.GetBlock(plot.UpCopy()).Id==0,
            "Tornado-damaged farmland reloads as bare soil without its crop or block entity");
        Check(Command("locate volcano 4096").Contains("Confirmed generated volcano"),"Vent index survived restart");
        Finish("restart");
    }
    void Upgrade(BlockPos spawn)
    {
        var states=Command("status")+Command("history 50");
        Check(states.Contains("volcanic-earthquake") && !states.Contains("supernatural-fog"),"Keeps volcanic and removes other saved events: "+states);
        Check(Command("locate volcano 4096").Contains("Confirmed generated volcano"),"Old vent still locatable");
        string[] expected=["game:air","game:rock-basalt","game:gravel-basalt-land-1","game:gravel-basalt-land-2",
            DisasterEffects.Melt,"game:water-still-7","game:burnedplanks-normal-charred-ud","game:rock-basalt"];
        for (int i=0;i<expected.Length;i++)
        {
            var p=new BlockPos(spawn.X/32*32+8+i,api.World.BlockAccessor.MapSizeY-15,spawn.Z/32*32+8,0);
            var actual=api.World.BlockAccessor.GetBlock(p,i is 4 or 5 ? BlockLayersAccess.Fluid : BlockLayersAccess.Solid);
            bool ok=i is 4 or 5 ? actual.LiquidCode==(i==4 ? "lava":"water") && actual.LiquidLevel==7 : actual.Code.ToString()==expected[i];
            if (i is 4 or 5 && actual.Id==0) ok=api.World.BlockAccessor.GetBlock(p,BlockLayersAccess.Solid).Code.Path is "rock-basalt" or "rock-obsidian";
            Check(ok,$"Legacy sample {i}: {actual.Code}, expected {expected[i]}");
        }
        bool restart=api.WorldManager.SaveGame.GetData("cataclysmchecks:upgraded")!=null;
        api.WorldManager.SaveGame.StoreData("cataclysmchecks:upgraded",new byte[]{1});
        Finish(restart ? "migration-restart" : "migration");
    }
}
