using System.Buffers.Binary;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Cataclysm;

public static class Volcanoes
{
    const string VentMarker="cataclysm:volcano";
    internal const string CraterSurfaceMarker="cataclysm:crater-surface-v1";
    internal static Column? Marker(IMapChunk? map,int seed,Column at)
    {
        var data=map?.GetModdata(VentMarker);
        if (data is {Length: 8}) return new(BinaryPrimitives.ReadInt32LittleEndian(data),BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4)));
        // Early saves marked a generated column without recording the vent coordinates.
        return data is {Length: >0} ? Center(seed,at) : null;
    }
    public static Column? GeneratedVent(ICoreServerAPI api,Column c)
    {
        var map=api.World.BlockAccessor.GetMapChunkAtBlockPos(new BlockPos(c.X,0,c.Z,0));
        return Marker(map,api.World.Seed,c);
    }
    // Sites stay well inside their 512-block cell. Adjacent columns use the same profile and crater rim.
    public static Column? Center(int seed,Column c)
    {
        int x=Dynamics.Grid(c.X,512), z=Dynamics.Grid(c.Z,512);
        int h=Dynamics.Hash(seed,x,z);
        return h%5==0 ? new Column(x*512+100+h%310,z*512+100+(h/313)%310) : null;
    }
    public static int? SummitHeight(ICoreServerAPI api,Column center)
    {
        if (GeneratedVent(api,center)!=center) return null;
        int size=GlobalConstants.ChunkSize;
        var map=api.World.BlockAccessor.GetMapChunk(center.X/size,center.Z/size);
        int y=map.WorldGenTerrainHeightMap[center.Z%size*size+center.X%size];
        return y>=api.World.SeaLevel+3 ? y : null;
    }
    public static void Register(ICoreServerAPI api,Action<Cell> record)
    {
        VolcanicGeology? geology = null;
        api.Event.InitWorldGenerator(() => geology = new VolcanicGeology(api.World), "standard");
        api.Event.ChunkColumnGeneration(req =>
        {
            if (geology == null) return;
            int size = GlobalConstants.ChunkSize, startX = req.ChunkX*size, startZ = req.ChunkZ*size;
            var middle = new Column(startX+size/2,startZ+size/2);
            var site = Center(api.World.Seed,middle);
            if (site is not Column center || center.DistanceSq(middle.X,middle.Z) > 122*122) return;
            if (!geology.RaiseColumn(req.Chunks,startX,startZ,center,api.World.SeaLevel)) return;

            byte[] marker = new byte[8];
            BinaryPrimitives.WriteInt32LittleEndian(marker,center.X);
            BinaryPrimitives.WriteInt32LittleEndian(marker.AsSpan(4),center.Z);
            var map = req.Chunks[0].MapChunk;
            map.SetModdata(VentMarker,marker);
            if (center.X/size == req.ChunkX && center.Z/size == req.ChunkZ)
            {
                int y = map.WorldGenTerrainHeightMap[(center.Z-startZ)*size+center.X-startX];
                if (y >= api.World.SeaLevel+3) record(new(center.X,y,center.Z));
            }
        }, EnumWorldGenPass.Terrain, "standard");
        void SurfacePass(IChunkColumnGenerateRequest req,bool afterVegetation)
        {
            int size=GlobalConstants.ChunkSize,x=req.ChunkX*size,z=req.ChunkZ*size;
            var map=req.Chunks[0].MapChunk;
            if (geology==null || Marker(map,api.World.Seed,new(x+size/2,z+size/2)) is not Column center) return;
            if (afterVegetation)
            {
                geology.ClearCraterPlants(req.Chunks,x,z,center);
                map.SetModdata(CraterSurfaceMarker,new byte[]{1});
            }
            else geology.ExposeCrater(req.Chunks,x,z,center);
        }
        api.Event.ChunkColumnGeneration(req=>SurfacePass(req,false),EnumWorldGenPass.TerrainFeatures,"standard");
        api.Event.ChunkColumnGeneration(req=>SurfacePass(req,true),EnumWorldGenPass.NeighbourSunLightFlood,"standard");
    }
}

// Cold, successive flows and ash beds drape the old land surface. Only the
// narrow feeder cuts into older country rock. Vanilla subsequently carves caves,
// places the soil profile, and generates deposits against the actual host IDs.
internal sealed class VolcanicGeology
{
    readonly int seed, basalt, andesite, tuff, scoria;
    readonly bool[] countryRock, surfaceCover, groundPlants;
    readonly int scree;
    readonly NormalizedSimplexNoise warp, beds;
    public VolcanicGeology(IWorldAccessor world)
    {
        seed = world.Seed;
        int Rock(string type) => world.GetBlock(new AssetLocation("game","rock-"+type))?.Id ?? throw new InvalidDataException("Missing vanilla rock "+type);
        basalt = Rock("basalt"); andesite = Rock("andesite"); tuff = Rock("tuff"); scoria=Rock("scoria");
        countryRock = world.Blocks.Select(b => b?.Code?.Domain == "game" && b.Code.Path.StartsWith("rock-")).ToArray();
        scree=world.GetBlock(new AssetLocation("game:gravel-basalt"))!.Id;
        surfaceCover=world.Blocks.Select(b=>b?.BlockMaterial is EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand).ToArray();
        // Clearing these plants after vegetation generation preserves both light and rain heights.
        groundPlants=world.Blocks.Select(b=>b?.BlockMaterial==EnumBlockMaterial.Plant && b.EntityClass==null &&
            b.LightAbsorption==0 && b.RainPermeable && b.Replaceable>=6000).ToArray();
        warp = NormalizedSimplexNoise.FromDefaultOctaves(3,1d/52,.50,seed+3071L);
        beds = NormalizedSimplexNoise.FromDefaultOctaves(2,1d/24,.48,seed+6089L);
    }

    internal readonly record struct Section(int Rise, int FeederDepth, double Distance, double Bedding,int TubeRoofDepth,int TubeHeight);
    internal Section Profile(Column center,int x,int z,int ground,int seaLevel)
    {
        double dx=x-center.X, dz=z-center.Z;
        if (dx*dx+dz*dz>=99*99 || ground<=seaLevel) return default;
        int key = Dynamics.Hash(seed,center.X,center.Z);
        double direction = (key%1009)*Math.Tau/1009;
        double along = dx*Math.Cos(direction)+dz*Math.Sin(direction);
        double across = -dx*Math.Sin(direction)+dz*Math.Cos(direction);
        double rough = warp.Noise(x,z)-.5, fold = beds.Noise(x,z)-.5;
        double distance = Math.Sqrt(along*along*.90+across*across*1.15);
        double angle = Math.Atan2(across,along);
        double radius = 74+(key/101%11) + 5*Math.Sin(3*angle+direction) + 3*Math.Cos(5*angle) + rough*20;
        double flank = Math.Max(0,1-distance/radius);
        if (flank==0) return default;
        double crater = 10+(key%5)+2*Math.Sin(2*angle+direction);
        double height = (42+key/43%19)*Math.Pow(flank,1.65);
        // Cut a bowl and a winding saddle through its lowest lip. Erosion fades at the toe.
        height -= Math.Max(0,1-distance/crater)*(.40*(42+key/43%19));
        double channel = across - 2.5*Math.Sin(along*.085+direction)*Math.Min(1,Math.Abs(along)/12);
        if (along>0) height -= 10*Math.Exp(-channel*channel/28)*Math.Min(1,along/7)*flank;
        double gullies = Math.Pow(.5+.5*Math.Cos(7*angle+rough*5+direction),5);
        height -= 6*gullies*flank*Math.Min(1,distance/20);
        double shore = Math.Clamp((ground-seaLevel)/7d,0,1);
        int rise = (int)Math.Round(Math.Max(0,height+fold*5*flank)*shore);
        double feeder = Math.Abs(across+fold*4);
        int depth = feeder<2.3 && Math.Abs(along)<15 ? (int)((26-Math.Abs(along))*(1-feeder/3)*shore) : 0;
        double tubeAxis=across-3.0*Math.Sin(along*.15+direction);
        int roof=5+(int)Math.Round(1.6*Math.Sin(along*.12)+rough*3);
        double halfWidth=2.1+.45*Math.Sin(along*.19);
        int tubeHeight=along>3 && along<56 && Math.Abs(tubeAxis)<halfWidth && rise>roof+4
            ? 1+(int)(2.3*Math.Sqrt(1-Math.Pow(tubeAxis/halfWidth,2))) : 0;
        return new(rise,depth,distance,fold*5+rough*5,roof,tubeHeight);
    }

    internal void ExposeCrater(IWorldChunk[] chunks,int startX,int startZ,Column center)
    {
        int size=GlobalConstants.ChunkSize;
        var map=chunks[0].MapChunk;
        for (int z=0;z<size;z++)
        for (int x=0;x<size;x++)
        {
            int wx=startX+x,wz=startZ+z;
            int index=z*size+x, top=map.WorldGenTerrainHeightMap[index], host=map.TopRockIdMap[index];
            int surface=CraterSurface(center,wx,wz,host);
            if (surface==0) continue;
            for (int y=top;y>Math.Max(1,top-6);y--)
            {
                var data=chunks[y/size].Data;
                int i=(y%size*size+z)*size+x;
                int old=data.GetBlockId(i,BlockLayersAccess.Solid);
                if (!surfaceCover[old] || data.GetFluid(i)!=0) break;
                data[i]=y==top ? surface : host;
            }
            ClearGroundPlants(chunks,x,z,top);
        }
    }

    internal int CraterSurface(Column center,int x,int z,int host)
    {
        long distance=center.DistanceSq(x,z);
        if (distance>60*60 || !VentRock(host)) return 0;
        double edge=23+34*beds.Noise(x,z)+6*(warp.Noise(x,z)-.5);
        if (distance>edge*edge) return 0;
        return distance>6*6 && beds.Noise(x+187,z-91)>.50 ? scree : host;
    }

    bool VentRock(int id)=>id==basalt || id==andesite || id==tuff || id==scoria;

    internal void ClearCraterPlants(IWorldChunk[] chunks,int startX,int startZ,Column center)
    {
        int size=GlobalConstants.ChunkSize;
        var map=chunks[0].MapChunk;
        for (int z=0;z<size;z++)
        for (int x=0;x<size;x++)
        {
            if (center.DistanceSq(startX+x,startZ+z)>60*60) continue;
            int top=map.WorldGenTerrainHeightMap[z*size+x];
            int floor=chunks[top/size].Data.GetBlockId((top%size*size+z)*size+x,BlockLayersAccess.Solid);
            if (VentRock(floor) || floor==scree) ClearGroundPlants(chunks,x,z,top);
        }
    }

    void ClearGroundPlants(IWorldChunk[] chunks,int x,int z,int top)
    {
        int size=GlobalConstants.ChunkSize;
        for (int y=top+1;y<=top+3 && y<chunks.Length*size;y++)
        {
            var data=chunks[y/size].Data;
            int index=(y%size*size+z)*size+x;
            if (!groundPlants[data.GetBlockId(index,BlockLayersAccess.Solid)] || data.GetFluid(index)!=0) break;
            data.SetBlockAir(index);
        }
    }

    internal bool RaiseColumn(IWorldChunk[] chunks,int startX,int startZ,Column center,int seaLevel)
    {
        int size = GlobalConstants.ChunkSize, ceiling = chunks.Length*size-2;
        var map = chunks[0].MapChunk;
        bool raised = false;
        for (int z=0; z<size; z++)
        for (int x=0; x<size; x++)
        {
            int index=z*size+x, ground=map.WorldGenTerrainHeightMap[index];
            var section=Profile(center,startX+x,startZ+z,ground,seaLevel);
            int top=Math.Min(ground+section.Rise,ceiling);
            if (top<=ground) continue;
            int surfaceRock=0;
            for (int y=Math.Max(2,ground-section.FeederDepth+1); y<=top; y++)
            {
                var data=chunks[y/size].Data;
                int i=(y%size*size+z)*size+x;
                if (y<=ground && !countryRock[data.GetBlockId(i,BlockLayersAccess.Solid)]) continue;
                // Slight outward dip. Thin tuff beds mark explosive intervals between coherent flows.
                int layer=(int)Math.Floor(y-ground + section.Distance*.23 + section.Bedding + 64);
                int overburden=top-y;
                bool inTube=section.TubeHeight>0 && overburden>=section.TubeRoofDepth && overburden<section.TubeRoofDepth+section.TubeHeight;
                int material=inTube ? 0 : y<=ground || section.Distance<4 ? basalt :
                    layer%13 is 0 or 1 ? tuff : section.Distance<25 && layer%17 is 6 or 7 ? scoria : layer%31<11 ? andesite : basalt;
                data[i]=material;
                if (y>ground) data.SetFluid(i,0);
                surfaceRock=material;
            }
            raised=true;
            map.WorldGenTerrainHeightMap[index]=(ushort)top;
            map.RainHeightMap[index]=(ushort)Math.Max(top,(int)map.RainHeightMap[index]);
            map.TopRockIdMap[index]=surfaceRock;
            map.YMax=(ushort)Math.Max(top,(int)map.YMax);
        }
        return raised;
    }
}
