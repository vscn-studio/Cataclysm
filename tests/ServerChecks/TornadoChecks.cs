using Cataclysm;
using System.Text.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace CataclysmChecks;

public sealed partial class ServerChecks
{
    void CheckTornadoTrack(Column center, int floor)
    {
        var blocks=api.World.BlockAccessor;
        var build=api.World.GetBlockAccessorBulkUpdate(true,true,false);
        build.ReadFromStagedByDefault=true;
        var soil=Required("game:soil-medium-none");
        BlockPos P(int x,int y,int z)=>new(center.X+x,floor+y,center.Z+z,0);
        for (int z=-14;z<=14;z++)
        for (int x=-14;x<=14;x++) build.SetBlock(soil.Id,P(x,0,z));
        api.World.TreeGenerators[new AssetLocation("game:englishoak")].GrowTree(build,P(0,0,0),
            new(){size=1.15f,skipForestFloor=true,otherBlockChance=0},new LCGRandom(9471));
        build.Commit();
        var crown=new List<BlockPos>();
        var wood=new List<BlockPos>();
        for (int z=-14;z<=14;z++)
        for (int x=-14;x<=14;x++)
        for (int h=1;h<=32;h++)
        {
            var pos=P(x,h,z);
            var block=blocks.GetBlock(pos);
            if (block.BlockMaterial==EnumBlockMaterial.Leaves) crown.Add(pos);
            if (block.BlockMaterial==EnumBlockMaterial.Wood) wood.Add(pos);
        }
        Check(wood.Count>=4 && crown.Count>30,"Native oak has a trunk and a branched crown");

        var server=api.ModLoader.GetModSystem<CataclysmMod>()!.Server!;
        int id=Id(Command($"trigger 11 ={center.X} ={floor} ={center.Z}"));
        var storm=server.Instance(id)!;
        var forward=Tornado.FallDirection(storm.Heading);
        BlockPos Plot(int across,int along,int h)=>P(forward.X*along-forward.Z*across,h,forward.Z*along+forward.X*across);
        var wall=Required("game:rock-granite");
        for (int h=1;h<=5;h++) blocks.SetBlock(wall.Id,Plot(0,1,h));
        wood.RemoveAll(p=>blocks.GetBlock(p).BlockMaterial!=EnumBlockMaterial.Wood);
        var flower=Required("game:flower-cornflower-free");
        var grass=Required("game:tallgrass-tall-free");
        var crop=Required("game:crop-flax-1");
        var farm=Required("game:farmland-moist-high");
        var plots=new[]{Plot(-3,4,0),Plot(-2,4,0),Plot(-1,4,0),Plot(0,4,0)};
        var sheltered=Plot(-5,4,0);
        var claimed=Plot(5,4,0);
        foreach (var pos in new[]{plots[2],plots[3],claimed,sheltered})
        {
            blocks.SetBlock(farm.Id,pos);
            var farmland=(BlockEntityFarmland)blocks.GetBlockEntity(pos)!;
            farmland.OnCreatedFromSoil(Required("game:soil-high-none"));
            if (!pos.Equals(plots[3]))
                Check(farmland.TryPlant(crop,null,null,new BlockSelection{Position=pos}),"Plants flax in native tilled soil");
        }
        blocks.SetBlock(flower.Id,plots[0].UpCopy());
        blocks.SetBlock(Required("game:soil-medium-normal").Id,plots[1]);
        blocks.SetBlock(grass.Id,plots[1].UpCopy());
        blocks.SetBlock(wall.Id,sheltered.UpCopy(2));
        Check(blocks.GetBlockEntity(plots[2]) is BlockEntityFarmland,"Planted native farmland has a live soil entity");
        var claim=LandClaim.CreateClaim("Windward field");
        claim.AddArea(new Cuboidi(claimed.DownCopy(),claimed.AddCopy(1,3,1)));
        api.World.Claims.Add(claim);
        try
        {
            Check(api.World.Claims.Get(claimed) is {Length: >0},"The protected comparison plot lies inside its claim");
            var observer=center.Offset(-forward.Z*220,forward.X*220);
            double duration=storm.Recede-storm.Onset;
            for (int tick=0;tick<36;tick++)
            {
                storm.Onset=api.World.Calendar.TotalDays-duration*tick*.0015;
                storm.Recede=storm.Onset+duration;
                server.Simulate([observer],[]);
            }
            int snapped=wood.Count(p=>blocks.GetBlock(p).BlockMaterial!=EnumBlockMaterial.Wood);
            int stripped=crown.Count(p=>blocks.GetBlock(p).BlockMaterial!=EnumBlockMaterial.Leaves);
            Check(snapped>=wood.Count/2 && stripped>=crown.Count/2 && blocks.GetBlock(Plot(0,1,1)).Id==wall.Id,
                $"A passing storm snaps a generated oak behind a blocked landing, wood {snapped}/{wood.Count}, leaves {stripped}/{crown.Count}");
            Check(blocks.GetBlock(plots[0].UpCopy()).Id==0 && blocks.GetBlock(plots[1].UpCopy()).Code.Path=="tallgrass-eaten-free" &&
                blocks.GetBlock(plots[1]).Id==soil.Id,
                "The moving swath uproots flowers, flattens tall grass and strips turf with a side observer 220 blocks away");
            Check(blocks.GetBlock(plots[2].UpCopy()).Id==0 && plots.Skip(2).All(p=>
                blocks.GetBlock(p).Code.Path=="soil-high-none" && blocks.GetBlockEntity(p)==null),
                "Planted and fallow tilth become bare soil of the same fertility and release their block entities");
            foreach (var p in new[]{claimed,sheltered})
                Check(blocks.GetBlock(p) is BlockFarmland && blocks.GetBlock(p).Variant["fertility"]=="high" && blocks.GetBlock(p.UpCopy()).Id==crop.Id &&
                    blocks.GetBlockEntity(p) is BlockEntityFarmland,
                    $"Protected plot at {p} keeps crop and farmland: {blocks.GetBlock(p.UpCopy()).Code}, {blocks.GetBlock(p).Code}");
            var blown=plots[2];
            api.WorldManager.SaveGame.StoreData("cataclysmchecks:torn-plot",JsonSerializer.SerializeToUtf8Bytes(new Cell(blown.X,blown.Y,blown.Z)));
            api.Logger.Notification("Tornado track check: {0}/{1} wood and {2}/{3} leaf blocks torn from the generated oak.",snapped,wood.Count,stripped,crown.Count);
        }
        finally { api.World.Claims.Remove(claim); Command("stop "+id); }
    }

    void CheckTornado(Column center, int floor)
    {
        var weather=new Site{Wind=.7,Rainfall=.8,Temperature=18};
        Check(Dynamics.Eligible(Hazard.ViolentTornado,weather,new()),"Storm onset away from volcanoes");
        weather.Rainfall=0;
        Check(!Dynamics.Eligible(Hazard.ViolentTornado,weather,new()),"Dry wind alone cannot spawn a tornado");
        var land=new Landscape(api);
        var blocks=api.World.BlockAccessor;
        var soil=Required("game:soil-medium-none");
        var planks=Required("game:planks-oak-ud");
        var roof=Required("game:slantedroofing-thatch-east-free");
        var trunk=Required("game:log-grown-oak-ud");
        var fallen=Required("game:log-placed-oak-we");
        BlockPos P(int dx,int dy,int dz)=>new(center.X+dx,floor+dy,center.Z+dz,0);
        var build=api.World.GetBlockAccessorBulkUpdate(true,true,false);
        for (int z=-8;z<=8;z++) for (int x=-8;x<=8;x++)
            build.SetBlock(soil.Id,P(x,0,z),BlockLayersAccess.Solid);
        for (int i=1;i<=4;i++) build.SetBlock(trunk.Id,P(0,i,0),BlockLayersAccess.Solid);
        build.Commit();
        Episode Storm(Column at)=>new(){Id=11,Kind=Hazard.ViolentTornado,Origin=at,Radius=16,
            Seed=918,GroundY=floor,TornadoGroundY=floor,Start=0,Onset=1,Recede=2,End=3};
        var e=Storm(center);
        var sim=new DisasterEffects(api,land,new(){BlockWritesPerSecond=8});
        void Sweep(Episode storm,double day,int attempts=1)
        {
            sim.Begin([center]); sim.Step(storm,day,attempts); sim.Commit();
        }
        Sweep(e,.7);
        Check(e.Displaced==0 && blocks.GetBlock(P(0,4,0)).Id==trunk.Id,"A forming funnel leaves terrain intact");
        sim.Begin([center.Offset(300,0)]); sim.Step(e,1,16); sim.Commit();
        Check(e.Displaced==0,"Distant observers can see a storm without simulating its terrain");
        Sweep(e,1,32);
        Check(e.Displaced==4 && Enumerable.Range(1,4).All(i=>blocks.GetBlock(P(i,1,0)).Id==fallen.Id &&
            blocks.GetBlock(P(0,i,0)).Id==0),"Four trunk sections topple east within eight writes");
        Check(e.Marks.Any(m=>m.Kind==TraceKind.Lightning) && e.Marks.Any(m=>m.Kind==TraceKind.WindDebris && m.BlockId==trunk.Id),
            "Cloud lightning and sampled trunk debris");
        Check(e.Marks.Any(m=>m.Kind==TraceKind.FallingTrunk && m.Y==floor+1 && m.TrunkLength==4 && m.BlockId==trunk.Id),
            "The falling trunk animation starts at the stump with the actual species and length");

        var wall=center.Offset(-2,3);
        var stripping=Storm(wall);
        for (int h=1;h<=3;h++) blocks.SetBlock(planks.Id,P(-2,h,3));
        blocks.SetBlock(roof.Id,P(-2,4,3));
        var claims=api.World.Claims;
        var claim=LandClaim.CreateClaim("Tornado fixture");
        claim.AddArea(new Cuboidi(P(-3,0,2),P(-1,5,4)));
        claims.Add(claim);
        try { Sweep(stripping,1); Check(stripping.Displaced==0,"Claimed roof and wall survive the wind"); }
        finally { claims.Remove(claim); }
        for (int i=0;i<5;i++) Sweep(stripping,1);
        Check(blocks.GetBlock(P(-2,4,3)).Id==0 && blocks.GetBlock(P(-2,2,3)).Id==0 &&
            blocks.GetBlock(P(-2,0,3)).Id==soil.Id,"Wind strips roof and exterior wall while preserving the ground");
        Check(api.World.GetEntitiesAround(P(-2,3,3).ToVec3d(),6,8,o=>o is EntityItem).Length>0,
            "Torn cladding produces native item entities");

        var item=api.World.GetItem(new AssetLocation("game:stone-basalt"));
        var open=api.World.SpawnItemEntity(new ItemStack(item),new Vec3d(center.X+1.5,floor+1.2,center.Z-1.5),new Vec3d())!;
        var under=api.World.SpawnItemEntity(new ItemStack(item),new Vec3d(center.X-1.5,floor+1.2,center.Z-1.5),new Vec3d())!;
        blocks.SetBlock(soil.Id,P(-2,4,-2));
        // The empty dedicated server puts new drops to sleep until a player approaches.
        open.State=EnumEntityState.Active;
        var physics=open.GetBehavior<EntityBehaviorPassivePhysics>()!;
        for (int tick=0;tick<6;tick++)
        {
            sim.LiftEntities(e,1,.1f);
            for (int frame=0;frame<3;frame++) { physics.OnPhysicsTick(1f/30); physics.AfterPhysicsTick(1f/30); }
        }
        Check(open.Pos.Y>floor+2.5 && Math.Abs(open.Pos.X-(center.X+1.5))>.2 && under.Pos.Motion.Length()<.0001,
            $"A loose stone spirals upwards while its sheltered twin stays still: {open.Pos.Y-floor:0.00}, {under.Pos.Motion}");
        blocks.SetBlock(roof.Id,P(0,1,0));
        Sweep(e,2.2);
        Check(blocks.GetBlock(P(0,1,0)).Id==roof.Id,"Recovery ends destructive wind");
        var end=Tornado.At(e,2).Center;
        Check(end.X>center.X+8 && e.Contains(end),"Swath travels downwind within its saved radius");
        e.Radius=new CataclysmConfig().EventRadius(Hazard.ViolentTornado,2);
        var mid=Tornado.At(e,1.5);
        Check(e.Radius==360 && mid.WindRadius==72 && Math.Abs(mid.Z-center.Z)>6,
            "The regional tornado changes course and has a 72-block nominal wind radius");
        var view=api.ModLoader.GetModSystem<CataclysmMod>()!.Server!.View(e);
        var sky=new TornadoSky(view,1.5,0);
        var later=new TornadoSky(view,1.5,40);
        double sampleX=mid.X+240,sampleZ=mid.Z-110;
        Check(Math.Abs(sky.CloudAt(sampleX,sampleZ)-later.CloudAt(sampleX,sampleZ))>.04 && sky.CloudAt(sampleX+2500,sampleZ)==0,
            "The native cloud banks turn over time and taper outside the storm");
        var shapes=Enumerable.Range(0,40).Select(t=>VortexForm.At(mid,120,e.Seed,e.Heading,t)).ToArray();
        Check(shapes.Max(f=>f.Pinch)>.8 && shapes.Min(f=>f.Pinch)==0 &&
            shapes.Max(f=>f.DustRadius)-shapes.Min(f=>f.DustRadius)>.12,
            "A narrowing waist and pulsing dust ring do not share a fixed radius");
        var grass=P(-5,1,1);
        blocks.SetBlock(Required("game:tallgrass-medium-free").Id,grass);
        var field=Storm(center.Offset(-5,1));
        Sweep(field,1);
        Check(blocks.GetBlock(grass).Code.Path=="tallgrass-eaten-free","The wind flattens exposed grass into its native regrowth stage");
        var stone=P(-6,1,1);
        var loose=Required("game:loosestones-granite-free");
        blocks.SetBlock(loose.Id,stone);
        var scatter=Storm(center.Offset(-6,1));
        Sweep(scatter,1);
        Check(blocks.GetBlock(stone).Id==0 && scatter.Marks.Any(m=>m.BlockId==loose.Id && m.Kind==TraceKind.WindDebris),
            "A native loose rock is torn free as debris");
    }
}
