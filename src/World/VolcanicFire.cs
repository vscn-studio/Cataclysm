using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Cataclysm;

public sealed partial class DisasterEffects
{
    const int MaxIgnitionsPerStep=4;
    static readonly BlockFacing[] flameFaces=[BlockFacing.UP,BlockFacing.NORTH,BlockFacing.EAST,BlockFacing.SOUTH,BlockFacing.WEST];

    // A fire occupies the air beside its fuel. Leave its fuel in place for vanilla
    // to animate and consume. The same fuel can be reached by several hot fronts.
    bool BurnFuel(Episode e,Cell fuel,bool ignite,double day)
    {
        var material=Read(fuel);
        if (!(Landscape.Plant(material) || material.BlockMaterial==EnumBlockMaterial.Wood) ||
            material.GetCombustibleProperties(api.World,null,Pos(fuel)) is not {BurnDuration: >0}) return false;
        if (ignitions.Values.Any(entry=>entry.Fuel==fuel)) return true;
        if (Read(fuel,Fluid).Id!=0 || !CanChange(fuel)) return false;
        Cell? open=null;
        foreach (var face in flameFaces)
        {
            var d=face.Normali;
            var at=new Cell(fuel.X+d.X,fuel.Y+d.Y,fuel.Z+d.Z);
            if (!Reach(e,new(at.X,at.Z)) || at.Y>=api.World.BlockAccessor.MapSizeY-1) continue;
            var neighbor=Read(at);
            if (neighbor.BlockMaterial==EnumBlockMaterial.Fire &&
                api.World.BlockAccessor.GetBlockEntity(Pos(at))?.GetBehavior<BEBehaviorBurning>()?.FuelPos is {} feeding &&
                feeding.X==fuel.X && feeding.Y==fuel.Y && feeding.Z==fuel.Z) return true;
            if (ignite && !open.HasValue && ignitions.Count<MaxIgnitionsPerStep && budget>0 && neighbor.Id==0 &&
                Read(at,Fluid).Id==0 && !ignitions.ContainsKey(at) && CanChange(at)) open=at;
        }
        if (open is not Cell flame) return false;
        ignitions.Add(flame,(fuel,e,day));
        budget--;
        return true;
    }

    void IgniteEdge(Episode e,Column center,int level,int reach,double day)
    {
        if (budget<=0 || ignitions.Count>=MaxIgnitionsPerStep) return;
        int start=Dynamics.Hash(e.Seed,center.X,center.Z)%4;
        for (int i=0;i<4;i++)
        {
            var d=Column.Neighbors[(i+start)%4];
            var c=center.Offset(reach*d.X,reach*d.Z);
            if (!Reach(e,c)) continue;
            int floor=land.Ground(c);
            var fuel=At(c,floor+1);
            if (Math.Abs(fuel.Y-level)>3 || !BurnFuel(e,fuel,true,day)) continue;
            Mark(e,fuel,TraceKind.Embers,day);
            return;
        }
    }

    void ScorchVent(Episode e,double day,int attempts)
    {
        int radius=Math.Min(e.Radius,e.Severity()>=4 ? 48 : 32);
        for (int i=0;i<attempts && budget>2;i++)
        {
            // Visit near columns first. Cycle back on a long eruption if a flank
            // was unloaded on the previous pass, or if a grass fire has burnt out.
            if ((uint)e.ScorchIndex>=craterColumns.Length || craterColumns[e.ScorchIndex].DistanceSq(0,0)>(long)radius*radius)
                e.ScorchIndex=0;
            var offset=craterColumns[e.ScorchIndex++];
            var c=e.Origin.Offset(offset.X,offset.Z);
            if (!Reach(e,c)) continue;
            int floor=land.Ground(c);
            if (Math.Abs(floor-e.GroundY)<=48) ScorchColumn(e,c,floor,5,true,day);
        }
    }

    void ScorchColumn(Episode e,Column c,int floor,int height,bool vent,double day)
    {
        var bed=At(c,floor);
        if (Read(At(c,floor+1),Fluid).Id!=0 || !CanChange(bed)) return;
        long distance=e.Origin.DistanceSq(c.X,c.Z);
        bool bare=vent && distance<=18*18;
        int pattern=Dynamics.Hash(e.Seed,c.X,c.Z);
        bool lit=false,scorched=false;
        // Free tallgrass is rain-permeable, so always inspect one cell above the rain map.
        int top=Math.Min(floor+height,Math.Min(api.World.BlockAccessor.MapSizeY-2,land.Surface(c)+1));
        for (int y=floor+1;y<=top && budget>1;y++)
        {
            var at=At(c,y);
            var b=Read(at);
            bool wood=b.Code.Path.StartsWith("log-grown-") || b.Code.Path.StartsWith("planks-");
            if (!wood && !Landscape.Plant(b)) continue;
            if (BurnFuel(e,at,vent && pattern%6==0,day))
            {
                lit=true;
                continue;
            }
            if (wood)
            {
                string axis=b.Variant.TryGetValue("orientation",out var orientation) && orientation is "ns" or "we" ? orientation : "ud";
                scorched|=Write(e,at,"game:burnedplanks-normal-charred-"+axis);
            }
            else if (!bare && b.Code.Path.StartsWith("tallgrass-") && Read(at with {Y=y-1}).BlockMaterial==EnumBlockMaterial.Soil)
                scorched|=Write(e,at,"game:tallgrass-eaten-free");
            else scorched|=Write(e,at,"game:air");
        }

        var soil=Read(bed);
        if (soil.Code.Path.StartsWith("soil-") && soil.Variant.ContainsKey("grasscoverage"))
            scorched|=Write(e,bed,bare && !lit ? "game:gravel-basalt" : soil.CodeWithVariant("grasscoverage","none").ToString());
        else if (soil.Code.Path.StartsWith("forestfloor-"))
            scorched|=Write(e,bed,bare && !lit ? "game:gravel-basalt" : "game:soil-low-none");

        if (lit || scorched && pattern%8==0) Mark(e,At(c,floor+1),TraceKind.Embers,day);
    }
}
