using Cataclysm;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace CataclysmChecks;

public sealed partial class ServerChecks
{
    void CheckCraterSurface(Column vent,VolcanicGeology geology)
    {
        var ba=api.World.BlockAccessor;
        int size=GlobalConstants.ChunkSize, sampled=0, grass=0, bare=0;
        for (int dz=-34;dz<=34;dz++)
        for (int dx=-34;dx<=34;dx++)
        {
            var c=vent.Offset(dx,dz);
            var map=ba.GetMapChunk(c.X/size,c.Z/size);
            int i=(c.Z%size)*size+c.X%size;
            if (geology.CraterSurface(vent,c.X,c.Z,map.TopRockIdMap[i])==0) continue;
            var p=new BlockPos(c.X,map.WorldGenTerrainHeightMap[i],c.Z,0);
            if (ba.GetBlock(p,BlockLayersAccess.Fluid).Id!=0) continue;
            sampled++;
            var floor=ba.GetBlock(p).Code.Path;
            if (floor.StartsWith("rock-") || floor=="gravel-basalt" || floor.StartsWith("ore-")) bare++;
            if (ba.GetBlock(p.UpCopy()).Code.Path.StartsWith("tallgrass-")) grass++;
        }
        File.AppendAllText(Path.Combine(dir,"volcano.txt"),$"\nUpper cone sampled {sampled}, native rock/ore/scree {bare}, tallgrass {grass}");
        Check(sampled>1200 && bare>sampled*.85 && grass==0,$"Generated upper slopes after vegetation: {bare}/{sampled} rocky, {grass} tallgrass");
        Check(geology.CraterSurface(vent,vent.X+64,vent.Z,Required("game:rock-basalt").Id)==0,"Natural foothills keep their biome vegetation");

        int cx=vent.X/size,cz=vent.Z/size;
        var chunk=ba.GetChunk(cx,0,cz);
        var old=chunk.MapChunk;
        Check(old.GetModdata(Volcanoes.CraterSurfaceMarker)!=null,"Completed new terrain carries the surface revision");
        int x=Math.Clamp(vent.X,cx*size+1,(cx+1)*size-5);
        var plots=Enumerable.Range(x,4).Select(wx=>new BlockPos(wx,old.WorldGenTerrainHeightMap[(vent.Z%size)*size+wx%size],vent.Z,0)).ToArray();
        var tall=Required("game:tallgrass-medium-free");
        var soil=Required("game:soil-medium-normal");
        var roof=Required("game:planks-oak-ud");
        var farm=Required("game:farmland-dry-medium");
        var ore=Required("game:ore-quartz-basalt");
        foreach (var p in plots)
        {
            ba.SetBlock(soil.Id,p);
            ba.SetBlock(tall.Id,p.UpCopy());
        }
        ba.SetBlock(roof.Id,plots[1].UpCopy(2));
        ba.SetBlock(farm.Id,plots[2]);
        ba.SetBlock(ore.Id,plots[3]);
        old.RemoveModdata(Volcanoes.CraterSurfaceMarker);
        var sim=new DisasterEffects(api,new Landscape(api),new(){BlockWritesPerSecond=8});
        void Reload()
        {
            sim.QueueOldCrater(new(cx,cz),[chunk]);
            for (int i=0;i<300 && old.GetModdata(Volcanoes.CraterSurfaceMarker)==null;i++)
            { sim.Begin([vent]); sim.RestoreCraterSurfaces(); sim.Commit(); }
        }
        Reload();
        Check(old.GetModdata(Volcanoes.CraterSurfaceMarker)!=null && ba.GetBlock(plots[0].UpCopy()).Id==0 &&
            ba.GetBlock(plots[0]).Id!=soil.Id,"Loaded legacy crater shed its old grass and turf within the write budget");
        Check(ba.GetBlock(plots[1].UpCopy(2)).Id==roof.Id && ba.GetBlock(plots[1]).Id==soil.Id && ba.GetBlock(plots[2]).Id==farm.Id &&
            ba.GetBlock(plots[3]).Id==ore.Id,"Old crater surface repair preserves roofs, farmland and exposed ore");
        ba.SetBlock(soil.Id,plots[0]);
        ba.SetBlock(tall.Id,plots[0].UpCopy());
        sim.QueueOldCrater(new(cx,cz),[chunk]);
        sim.Begin([vent]); sim.RestoreCraterSurfaces(); sim.Commit();
        Check(ba.GetBlock(plots[0].UpCopy()).Id==tall.Id,"Repair is not repeated after the revision is committed");

        // Remove the test plots before running the connected-crater lava scenario.
        foreach (var p in plots)
        {
            ba.SetBlock(0,p.UpCopy(2)); ba.SetBlock(0,p.UpCopy());
            ba.SetBlock(old.TopRockIdMap[p.Z%size*size+p.X%size],p);
        }
    }
}
