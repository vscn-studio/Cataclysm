using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Cataclysm;

public sealed partial class DisasterEffects
{
    // Cursors live only while a column is loaded. A partial pass is safe to repeat.
    readonly Queue<(Column Chunk,Column Vent,int Cursor)> oldCraters=new();
    readonly List<IMapChunk> completedCraters=[];
    VolcanicGeology? oldGeology;

    internal void QueueOldCrater(Vec2i coord,IWorldChunk[] chunks)
    {
        var map=chunks[0].MapChunk;
        int size=GlobalConstants.ChunkSize;
        var middle=new Column(coord.X*size+size/2,coord.Y*size+size/2);
        if (map.GetModdata(Volcanoes.CraterSurfaceMarker)!=null || Volcanoes.Marker(map,api.World.Seed,middle) is not Column vent) return;
        int dx=Math.Clamp(vent.X,coord.X*size,coord.X*size+size-1)-vent.X;
        int dz=Math.Clamp(vent.Z,coord.Y*size,coord.Y*size+size-1)-vent.Z;
        if (dx*dx+dz*dz<=60*60) oldCraters.Enqueue((new(coord.X,coord.Y),vent,0));
    }

    internal void RestoreCraterSurfaces()
    {
        int size=GlobalConstants.ChunkSize;
        int samples=256;
        for (int n=Math.Min(16,oldCraters.Count);n>0 && samples>0 && budget>=2;n--)
        {
            var (chunk,vent,i)=oldCraters.Dequeue();
            var map=api.World.BlockAccessor.GetMapChunk(chunk.X,chunk.Z);
            if (map==null || map.GetModdata(Volcanoes.CraterSurfaceMarker)!=null) continue;
            oldGeology??=new VolcanicGeology(api.World);
            while (i<size*size && samples>0 && budget>=2)
            {
                samples--;
                var c=new Column(chunk.X*size+i%size,chunk.Z*size+i/size);
                int surface=oldGeology.CraterSurface(vent,c.X,c.Z,map.TopRockIdMap[i]);
                if (surface!=0 && map.RainHeightMap[i]==map.WorldGenTerrainHeightMap[i])
                {
                    if (!Nearby(c)) break;
                    RestoreCraterColumn(c,map.WorldGenTerrainHeightMap[i],surface);
                }
                i++;
            }
            if (i==size*size) completedCraters.Add(map);
            else oldCraters.Enqueue((chunk,vent,i));
        }
    }

    void RestoreCraterColumn(Column c,int height,int surface)
    {
        var bed=At(c,height);
        var above=bed with {Y=height+1};
        var cover=Read(above);
        if (cover.Id!=0 && !(cover.Code.Domain=="game" && cover.Code.Path.StartsWith("tallgrass-"))) return;
        if (Read(above,Fluid).Id!=0 || Read(bed,Fluid).Id!=0 || !CanChange(bed) || !CanChange(above)) return;
        var ground=Read(bed);
        if (ground.Code.Domain!="game") return;
        string path=ground.Code.Path;
        if (path.StartsWith("soil-") || path.StartsWith("forestfloor-"))
            Set(bed,api.World.Blocks[surface],Solid);
        else if (!(path.StartsWith("rock-") || path.StartsWith("ore-") || path=="gravel-basalt")) return;
        if (cover.Id!=0) Set(above,Resolve("game:air"),Solid);
    }
}
