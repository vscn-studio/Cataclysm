using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Cataclysm;

public sealed class Landscape(ICoreServerAPI api)
{
    readonly IBlockAccessor blocks = api.World.BlockAccessor;
    public int Surface(Column c) => blocks.GetRainMapHeightAt(c.X, c.Z);
    public bool Loaded(Column c) => c.X >= 0 && c.Z >= 0 && c.X < blocks.MapSizeX && c.Z < blocks.MapSizeZ
        && blocks.GetMapChunkAtBlockPos(new BlockPos(c.X, 0, c.Z, 0)) != null
        && blocks.GetChunkAtBlockPos(c.X, Math.Max(1, Surface(c)), c.Z) != null;
    public Block Block(Column c, int y, int layer = BlockLayersAccess.Solid) =>
        blocks.GetBlock(new BlockPos(c.X, y, c.Z, 0), layer);
    public static bool Plant(Block b) => b.BlockMaterial is EnumBlockMaterial.Plant or EnumBlockMaterial.Leaves;
    public static bool IsAsh(Block b) => b.Code.Domain == "game" && b.Code.Path.StartsWith("gravel-basalt-land-");
    public static bool Terrain(Block b) => b.BlockMaterial is EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand
        || b.Code.Path.StartsWith("rock-") || b.Code.Path.StartsWith("ore-");
    public int Ground(Column c)
    {
        int y = Surface(c);
        while (y > 1)
        {
            var b = Block(c,y);
            if (b.Id != 0 && !Plant(b) && !IsAsh(b) && b.BlockMaterial != EnumBlockMaterial.Wood && b.CollisionBoxes?.Length > 0) break;
            y--;
        }
        return y;
    }
    public Site Read(Column c)
    {
        int ground = Ground(c);
        var position = new BlockPos(c.X, ground, c.Z, 0);
        var wind = blocks.GetWindSpeedAt(position);
        var climate = blocks.GetClimateAt(position,EnumGetClimateMode.NowValues);
        var site = new Site { At = c, Y = ground, Temperature = climate.Temperature, Rainfall = climate.Rainfall,
            Heading = Math.Atan2(wind.Z,wind.X), Wind = Math.Sqrt(wind.X*wind.X + wind.Z*wind.Z) };
        foreach (var dir in Column.Neighbors)
        {
            var flank = c.Offset(dir.X*8, dir.Z*8);
            if (Loaded(flank)) site.Slope = Math.Max(site.Slope,Math.Abs(Ground(flank)-ground));
        }
        if (Volcanoes.GeneratedVent(api,c) is Column vent && Volcanoes.SummitHeight(api,vent).HasValue)
            site.VentAt = vent;
        return site;
    }
    public int StormSurface(Column c)
    {
        int top=Surface(c);
        if (Block(c,top,BlockLayersAccess.Fluid).IsLiquid()) return top;
        int y=Ground(c);
        while (y>1)
        {
            var b=Block(c,y);
            if (b.Id!=0 && !Plant(b) && b.BlockMaterial!=EnumBlockMaterial.Wood && !DisasterEffects.WindCladding(b)) break;
            y--;
        }
        return y;
    }
    public string CrossSection(Column c, int depth)
    {
        var bands = new List<string>();
        int start = Ground(c), bottom = Math.Max(1, start-depth+1);
        while (start >= bottom)
        {
            var block = Block(c,start);
            int y = start;
            while (y > bottom && Block(c,y-1).Id == block.Id) y--;
            bands.Add($"{start}–{y} {block.Code}");
            start = y-1;
        }
        return string.Join(", ",bands);
    }
}
