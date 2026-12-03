using Cataclysm;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CataclysmChecks;

public sealed partial class ServerChecks
{
    void FluidFixture(BlockPos spawn)
    {
        var land=new Landscape(api);
        var c=new Column(spawn.X/32*32+16,spawn.Z/32*32+16);
        int y=api.World.BlockAccessor.MapSizeY-18;
        CheckTornado(c.Offset(-31,0),y-23);
        CheckTornadoTrack(c.Offset(25,25),y-23);
        var ba=api.World.BlockAccessor;
        var bulk=api.World.GetBlockAccessorBulkUpdate(true,true,false);
        var soil=Required("game:soil-medium-none");
        var granite=Required("game:rock-granite");
        BlockPos P(int x,int h,int z)=>new(c.X+x,y+h,c.Z+z,0);
        for (int z=-12;z<=12;z++) for (int x=-12;x<=12;x++) for (int h=-8;h<=6;h++)
        {
            bulk.SetBlock(h==0 ? soil.Id : h<0 ? granite.Id : 0,P(x,h,z),BlockLayersAccess.Solid);
            bulk.SetBlock(0,P(x,h,z),BlockLayersAccess.Fluid);
        }
        bulk.Commit();
        var sim=new DisasterEffects(api,land,new(){BlockWritesPerSecond=150});
        Episode Event(Hazard h,Column at)=>new(){Id=72,Kind=h,Origin=at,Radius=11,Seed=413,GroundY=y,Onset=0,Recede=1,End=2};
        void Run(Episode e,int ticks)
        {
            for (int t=0;t<ticks;t++) { sim.Begin([c]); sim.Step(e,.6,40); sim.Commit(); }
        }
        // Upgrade a previous session's reversible terrain changes without touching subsequent player edits.
        var original=P(-8,1,2);
        var rebuilt=P(-9,1,2);
        var oldLayer=Required("game:gravel-basalt-land-1");
        ba.SetBlock(oldLayer.Id,original);
        ba.SetBlock(granite.Id,rebuilt);
        var saved=new WorldState();
        var former=Event(Hazard.Ashfall,c);
        saved.Events.Add(former);
        foreach (var p in new[]{original,rebuilt})
            former.Covers.Add(new(new(p.X,p.Y,p.Z),BlockLayersAccess.Solid,"game:air",oldLayer.Code.ToString()));
        DisasterServer.RetireAshLayers(saved);
        DisasterServer.RetireAshLayers(saved);
        Check(former.Covers.Count==0 && saved.LegacyCovers.Count==2,"Loading the same event twice does not duplicate retired covers");
        int cleanup=0;
        sim.Begin([c]); sim.Recover(saved.LegacyCovers,ref cleanup,8); sim.Commit();
        Check(ba.GetBlock(original).Id==0 && ba.GetBlock(rebuilt).Id==granite.Id,"Migration restores recorded surfaces and respects later construction");
        ba.SetBlock(Required("game:tallgrass-medium-free").Id,P(0,1,0));
        var gas=Event(Hazard.GasLeak,c);
        Run(gas,5);
        Check(ba.GetBlock(P(0,1,0)).Code.Path=="tallgrass-medium-free","An isolated gas outlet leaves vegetation intact");
        Check(gas.Reached.Count>15 && gas.Marks.Any(m=>m.Kind==TraceKind.Gas),"Gas spreads to adjacent connected cells");
        var pyro=Event(Hazard.PyroclasticFlow,c.Offset(-7,-7));
        ba.SetBlock(Required("game:log-grown-oak-ud").Id,P(-7,1,-7));
        Run(pyro,2);
        Check(ba.GetBlock(P(-7,1,-7)).Code.Path.StartsWith("burnedplanks-"),"Native charred wood in current");
        Check(pyro.Marks.Any(m=>m.Kind==TraceKind.GroundCloud),"Cloud contact samples");
        var meadow=c.Offset(5,2);
        ba.SetBlock(Required("game:soil-medium-normal").Id,P(5,0,2));
        ba.SetBlock(Required("game:tallgrass-medium-free").Id,P(5,1,2));
        var hotMeadow=Event(Hazard.PyroclasticFlow,meadow);
        Run(hotMeadow,1);
        var roots=P(5,1,2);
        Check(ba.GetBlock(P(5,0,2)).Code.Path=="soil-medium-none" && ba.GetBlock(roots).Code.Path=="tallgrass-eaten-free" &&
            ba.GetBlockEntity(roots)!=null,"Scorched meadow uses the vanilla temperature-dependent regrowth timer");
        var collapse=Event(Hazard.Caldera,c.Offset(7,7));
        Run(collapse,1);
        Check(collapse.Displaced>0 && ba.GetBlock(P(7,0,7)).Id==0,"Caldera exposes the local rock succession");
        var pool=Event(Hazard.Caldera,c.Offset(-7,7));
        for (int x=-8;x<=-6;x++) for (int z=6;z<=8;z++) for (int h=0;h>=-3;h--) ba.SetBlock(0,P(x,h,z));
        sim.Begin([c]); sim.FillRainPool(pool); sim.Commit();
        Check(ba.GetBlock(P(-7,-3,7),BlockLayersAccess.Fluid).LiquidCode=="water",$"Rain fills closed crater: ground={land.Ground(pool.Origin)}, rim={land.Ground(pool.Origin.Offset(2,0))}, rain height={land.Surface(pool.Origin)}, placed={pool.LakeSurvey}, cell={ba.GetBlock(P(-7,-3,7),BlockLayersAccess.Fluid).Code}");
        var drain=Event(Hazard.Caldera,c.Offset(-7,-2));
        for (int x=-9;x<=-5;x++) for (int h=0;h>=-3;h--) ba.SetBlock(0,P(x,h,-2));
        ba.SetBlock(0,P(-9,-4,-2));
        sim.Begin([c]); sim.FillRainPool(drain); sim.Commit();
        Check(ba.GetBlock(P(-7,-3,-2),BlockLayersAccess.Fluid).Id==0,"Water does not perch above a lower crater outlet");
        var small=Event(Hazard.VolcanicBombs,c.Offset(8,0)); small.NextLaunch=2;
        small.Impacts.Enqueue(new(c.X+8,y+1,c.Z,1));
        sim.Begin([c.Offset(300,0)]); sim.Step(small,.6,40); sim.Commit();
        Check(small.Impacts.Count==1 && !small.Marks.Any(m=>m.Kind==TraceKind.Fall),"An unobserved landing waits for the affected ground");
        Run(small,1);
        Check(ba.GetBlock(P(8,0,0)).Code.Path=="rock-basalt" && ba.GetBlock(P(9,0,0)).Id!=0,"Small lapilli leave a single cooling rock");
        var large=Event(Hazard.VolcanicBombs,c.Offset(1,8)); large.NextLaunch=2;
        large.Impacts.Enqueue(new(c.X+1,y+1,c.Z+8,3));
        Run(large,1);
        Check(ba.GetBlock(P(1,-1,8)).Code.Path=="rock-basalt" && ba.GetBlock(P(3,0,8)).Id==0,"Large bomb excavates below the surface and opens a wider crater");
        var quake=Event(Hazard.VolcanicQuake,c);
        Run(quake,10);
        Check(quake.Marks.Any(m=>m.Kind==TraceKind.Dust && m.BlockId>0),"Quake chips actually sampled blocks");

        var source=c.Offset(-6,4);
        var water=Required("game:water-still-7");
        var gully=c.Offset(3,-8);
        for (int i=0;i<5;i++)
        {
            for (int depth=0;depth<=i;depth++) ba.SetBlock(0,P(3+i,-depth,-8),BlockLayersAccess.Solid);
            ba.SetBlock(water.Id,P(3+i,-i,-8),BlockLayersAccess.Fluid);
        }
        var lahar=Event(Hazard.Lahar,gully);
        Run(lahar,3);
        Check(lahar.Reached.Contains(gully.Offset(4,0)) && lahar.Marks.Any(m=>m.Kind==TraceKind.Mud),"Lahar follows the lower connected channel");
        Check(ba.GetBlock(P(7,-4,-8),BlockLayersAccess.Solid).Code.Path=="muddygravel","Mud settles in the water channel");
        var sediment=Event(Hazard.Ashfall,gully);
        ba.SetBlock(water.Id,P(4,1,-8),BlockLayersAccess.Fluid);
        Run(sediment,12);
        Check(sediment.WetAsh!=null && sediment.Marks.Any(m=>m.Kind==TraceKind.WaterAsh),"Falling ash marks exposed water as a lahar source");
        var eruption=Event(Hazard.Eruption,source);
        var fuel=P(-5,1,4);
        var fuelAbove=fuel.UpCopy();
        var grass=Required("game:tallgrass-medium-free");
        ba.SetBlock(grass.Id,fuel);
        for (int dx=-2;dx<=2;dx++)
        for (int dz=-2;dz<=2;dz++)
            if (dx*dx+dz*dz<=4 && dx*dx+dz*dz>1) ba.SetBlock(grass.Id,P(-6+dx,1,4+dz));
        Run(eruption,1);
        var fire=ba.GetBlockEntity(fuelAbove)?.GetBehavior<BEBehaviorBurning>();
        Check(ba.GetBlock(fuelAbove).Code.Path=="fire" && fire?.IsBurning==true && fire.FuelPos==fuel &&
            fire.remainingBurnDuration>0 && ba.GetBlock(fuel).Id==grass.Id &&
            eruption.Marks.Any(m=>m.Kind==TraceKind.Ignition && m.X==fuelAbove.X && m.Y==fuelAbove.Y && m.Z==fuelAbove.Z),
            $"Lava beside rain-permeable tallgrass starts a fueled native fire: {ba.GetBlock(fuelAbove).Code} fuel={fire?.FuelPos} burning={fire?.IsBurning}");
        Check(eruption.ScorchIndex>0 && eruption.Marks.Any(m=>m.Kind==TraceKind.Embers) &&
            Enumerable.Range(-2,5).Any(dx=>ba.GetBlock(P(-6+dx,0,4)).Code.Path=="gravel-basalt"),
            "A manually sited eruption burns off the green surface and sends visible embers");
        Check(ba.GetBlock(P(-6,1,4),BlockLayersAccess.Fluid).Code.ToString()==DisasterEffects.Melt,"Eruption placed an actual lava source");
        var wet=Event(Hazard.Eruption,c.Offset(6,-5));
        Run(wet,1);
        var contact=P(7,1,-5);
        ba.SetBlock(water.Id,contact,BlockLayersAccess.Fluid);
        water.OnNeighbourBlockChange(api.World,contact,contact.WestCopy());
        api.World.BlockAccessor.TriggerNeighbourBlockUpdate(contact);
        bool flowing=false, collision=false;
        var seen=new HashSet<string>();
        var root=Id(Command($"trigger 38 ={c.X} ={y} ={c.Z}"));
        var server=api.ModLoader.GetModSystem<CataclysmMod>()!.Server!;
        var bombs=server.Instance(root)!;
        string flight="no despawn";
        void Landing(Entity ent,EntityDespawnData data)
        {
            if (ent is not EntityThrownStone) return;
            var at=ent.Pos.AsBlockPos;
            flight=$"{data.Reason} at offset {at.X-c.X}/{at.Y-y}/{at.Z-c.Z}, phase {bombs.Stage(api.World.Calendar.TotalDays)}, " +
                $"loaded {land.Loaded(new(at.X,at.Z))}, queued {bombs.Impacts.Count}, block {ba.GetBlock(at).Code}";
        }
        api.Event.OnEntityDespawn+=Landing;
        int last=0;
        void Observe()
        {
            Guard(()=>
            {
                server.Simulate([c],[]);
                // The 1.23 server skips physics for entities with zero watching clients.
                // Drive only the real stone's built-in physics in this empty fixture.
                foreach (var id in bombs.Bombs.ToArray())
                {
                    var entity=api.World.GetEntityById(id);
                    var physics=entity?.GetBehavior<EntityBehaviorPassivePhysics>();
                    if (entity==null || physics==null || entity.IsTracked!=0) continue;
                    for (int frame=0;frame<18 && entity.Alive;frame++)
                    {
                        physics.OnPhysicsTick(1f/30);
                        physics.AfterPhysicsTick(1f/30);
                    }
                }
                for (int z=-12;z<=12;z++) for (int x=-12;x<=12;x++)
                {
                    var f=ba.GetBlock(P(x,1,z),BlockLayersAccess.Fluid);
                    if (f.Id!=0) seen.Add(f.Code.Path);
                    if (f.BlockMaterial==EnumBlockMaterial.Lava && f.LiquidLevel is >0 and <7) flowing=true;
                    string solid=ba.GetBlock(P(x,1,z),BlockLayersAccess.Solid).Code.Path;
                    collision |= solid is "rock-basalt" or "rock-obsidian";
                }
                if (++last<20) { api.Event.RegisterCallback(_=>Observe(),600); return; }
                Check(ba.GetBlock(fuel).Id!=grass.Id && ba.GetBlock(fuelAbove).BlockMaterial!=EnumBlockMaterial.Fire,
                    "The native burning behaviour consumed its fuel and extinguished");
                Check(flowing,"Vanilla finite spreading independently advanced from one feeder. Observed "+string.Join(",",seen));
                Check(collision,"Vanilla water contact produced basalt or obsidian. Observed "+string.Join(",",seen));
                api.Event.OnEntityDespawn-=Landing;
                Check(bombs.Launched>0 && bombs.Marks.Any(m=>m.Kind==TraceKind.Fall),
                    $"Native thrown stone impact: launched {bombs.Launched}, airborne {bombs.Bombs.Count}, radius {bombs.Radius}, {flight}");
                Command("stop "+root);
                server.Simulate([c],[]);
                sim.Begin([c]); sim.Recover(eruption,3); sim.Commit();
                Check(ba.GetBlock(P(-6,1,4),BlockLayersAccess.Fluid).Id==0 && ba.GetBlock(P(-6,1,4)).Code.Path=="rock-basalt","Source cools to native basalt");
                Check(Command("start 10").Contains("warning"),"Persistent warning phase");
                Check(Command("start 11").Contains("warning"),"Persistent tornado warning");
                api.WorldManager.SaveGame.StoreData("cataclysmchecks:volcano-only",new byte[]{1});
                Finish("fresh");
            });
        }
        Observe();
    }
}
