using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Cataclysm;

public sealed partial class DisasterEffects
{
    readonly List<(ItemStack Stack, Vec3d Position, Vec3d Motion)> windDrops=[];
    readonly ItemAxe treeAxe=new();

    bool WindObserved(Tornado wind)
    {
        double radius=config.PlayerActivityRadius+1.5*wind.WindRadius;
        return players.Any(p=>p.DistanceSq(wind.Center.X,wind.Center.Z)<=radius*radius);
    }

    internal void LiftEntities(Episode e, double day, float dt)
    {
        var wind=Tornado.At(e,day);
        if (!WindObserved(wind) || !land.Loaded(wind.Center) || e.TornadoGroundY is not int floor) return;
        var form=VortexForm.At(wind,Tornado.CloudY(api,floor)-floor,e.Seed,e.Heading,api.World.ElapsedMilliseconds*.001);
        double reach=Math.Min(form.Height,api.World.BlockAccessor.MapSizeY-floor);
        var center=new Vec3d(wind.X,floor+.48*reach,wind.Z);
        foreach (var entity in api.World.GetEntitiesAround(center,(float)(wind.WindRadius*2.5),(float)(reach*.65+4),
            entity=>entity.Alive && entity is EntityItem or EntityAgent and not EntityPlayer))
        {
            double lift=entity is EntityItem item ? (item.Itemstack?.Block!=null ? .77 : 1.07) : .72;
            wind.Lift(api.World,entity.Pos,floor,form,entity.EntityId,lift,config.ProtectClaims,dt);
        }
    }

    static string? TreeWood(Block b) => b.BlockMaterial==EnumBlockMaterial.Wood
        ? b.Attributes?["treeFellingGroupCode"].AsString() : null;

    internal static bool WindCladding(Block b)
    {
        string code=b.FirstCodePart();
        return code.StartsWith("slantedroofing",StringComparison.Ordinal) || code is
            "shingleblock" or "shingleslab" or "shinglestairs" or "planks" or "plankslab" or "plankstairs" or
            "daub" or "plaster" or "wattlefence" or "glass" or "glasspane" or "glassslab" or "claybricks" or "stonebricks" or "cobblestone";
    }

    void TornadoStep(Episode e, double day, int iterations, Random rng)
    {
        var wind=Tornado.At(e,day);
        var eye=wind.Center;
        int floor=e.TornadoGroundY ?? e.GroundY;
        if (day>=e.NextBurst)
        {
            double angle=rng.NextDouble()*Math.Tau;
            double distance=wind.WindRadius*(.5+rng.NextDouble());
            var cloud=eye.Offset((int)(distance*Math.Cos(angle)),(int)(distance*Math.Sin(angle)));
            Mark(e,At(cloud,Tornado.CloudY(api,floor)-rng.Next(3,12)),TraceKind.Lightning,day);
            e.NextBurst=day+(.008+.010*rng.NextDouble());
        }
        if (!WindObserved(wind)) return;
        ClearWindfall(e,wind,day,iterations);
        // Sweep across the moving core. The outer circulation strips scattered columns.
        var next=Tornado.At(e,day+(e.Recede-e.Onset)*.001);
        double dx=next.X-wind.X, dz=next.Z-wind.Z, stride=Math.Max(.000001,Math.Max(Math.Abs(dx),Math.Abs(dz)));
        int halfWidth=Math.Clamp((int)(wind.WindRadius*.16),1,12);
        for (int i=0;i<iterations && budget>0;i++)
        {
            Column c;
            if (i<=2*halfWidth)
            {
                int across=(i+1)/2*(i%2==0 ? -1 : 1);
                c=eye.Offset((int)Math.Round(-across*dz/stride),(int)Math.Round(across*dx/stride));
            }
            else
            {
                double r=.87*wind.WindRadius*Math.Pow(rng.NextDouble(),.8), angle=Math.Tau*rng.NextDouble();
                c=eye.Offset((int)Math.Round(r*Math.Cos(angle)),(int)Math.Round(r*Math.Sin(angle)));
            }
            if (e.Contains(c) && land.Loaded(c)) StripColumn(e,c,wind,day,rng);
        }
    }

    void StripColumn(Episode e, Column c, Tornado wind, double day, Random rng)
    {
        int surface=land.Surface(c);
        int top=Math.Min(api.World.BlockAccessor.MapSizeY-2,surface+1);
        Cell? exposed=null;
        bool open=true;
        for (int y=top; y>=2 && budget>0; y--)
        {
            var at=At(c,y);
            if (Read(at,Fluid).IsLiquid()) break;
            var block=Read(at);
            if (block.Id==0) continue;
            if (TreeWood(block) is string wood)
            {
                if (open && e.Windfall.Count==0) FellTrunk(e,c,y,wood,wind,day);
                break;
            }
            if (block.BlockMaterial==EnumBlockMaterial.Plant || block is BlockPlant)
            {
                if (!open) break;
                if (block.Code.Path.StartsWith("tallgrass-",StringComparison.Ordinal))
                {
                    if (block.Code.Path!="tallgrass-eaten-free")
                        WindChange(e,at,block,Resolve("game:tallgrass-eaten-free"),wind,day);
                }
                else if (!WindChange(e,at,block,api.World.Blocks[0],wind,day)) break;
                continue;
            }
            if (block is BlockFarmland && block.Code.Domain=="game")
            {
                if (open && Read(at with {Y=y+1}).Id==0)
                    WindChange(e,at,block,Resolve($"game:soil-{block.Variant["fertility"]}-none"),wind,day);
                break;
            }
            if (block.FirstCodePart()=="soil" && block.Variant.TryGetValue("grasscoverage",out var cover) && cover!="none")
            {
                if (open && wind.Center.DistanceSq(c.X,c.Z)<=Math.Pow(.35*wind.WindRadius,2))
                    WindChange(e,at,block,api.World.GetBlock(block.CodeWithVariant("grasscoverage","none")),wind,day);
                break;
            }
            bool loose=block.FirstCodePart() is "loosestones" or "loosestick" or "looseflints";
            bool cladding=WindCladding(block);
            if (!cladding && !loose && block.BlockMaterial!=EnumBlockMaterial.Leaves) break;
            if ((open || ExposedFace(c,y,surface)) && (exposed==null || rng.Next(3)==0)) exposed=at;
            if (cladding) open=false;
        }
        if (exposed is Cell part) WindChange(e,part,Read(part),api.World.Blocks[0],wind,day);
    }

    bool WindChange(Episode e,Cell part,Block torn,Block? replacement,Tornado wind,double day)
    {
        if (budget<=0 || replacement==null || torn.Id==replacement.Id || !CanReplace(part,torn is BlockFarmland)) return false;
        Set(part,replacement,Solid);
        e.Displaced++;
        Mark(e,part,TraceKind.WindDebris,day,torn.Id);
        if (replacement.Id!=0 || windDrops.Count>=5) return true;
        var drops=torn.GetDrops(api.World,Pos(part),null);
        if (drops is not {Length: >0} || drops[0]==null) return true;
        double dx=part.X+.5-wind.X, dz=part.Z+.5-wind.Z, distance=Math.Max(1,Math.Sqrt(dx*dx+dz*dz));
        windDrops.Add((drops[0],new(part.X+.5,part.Y+.7,part.Z+.5),new(-.23*dz/distance,.22,.23*dx/distance)));
        return true;
    }

    bool ExposedFace(Column c, int y, int surface)
    {
        if (y>=surface) return true;
        foreach (var side in Column.Neighbors)
        {
            // Follow an open face past a one-block eave to check for open sky.
            var next=c;
            for (int i=0;i<2;i++)
            {
                next=next.Offset(side.X,side.Z);
                if (!land.Loaded(next) || Read(At(next,y)).Id!=0) break;
                if (land.Surface(next)<y) return true;
            }
        }
        return false;
    }

    void FellTrunk(Episode e,Column c,int y,string wood,Tornado wind,double day)
    {
        int root=y;
        while (root>2 && TreeWood(Read(At(c,root-1)))==wood) root--;
        var stump=At(c,root);
        if (!CanReplace(stump)) return;
        var connected=treeAxe.FindTree(api.World,Pos(stump),out _,out _);
        var air=api.World.Blocks[0];
        var step=Tornado.FallDirection(e.Heading);
        string axis=step.X==0 ? "ns" : "we";
        bool clear=true;
        int laid=0;
        var topBlock=Read(At(c,y));
        for (int h=y;h>=root && budget>0;h--)
        {
            var source=At(c,h);
            var log=Read(source);
            if (!CanReplace(source)) break;
            int offset=y-h+1;
            var to=c.Offset(step.X*offset,step.Z*offset);
            if (clear && budget>=2 && e.Contains(to) && land.Loaded(to) &&
                log.Variant.ContainsKey("type") && log.Variant.ContainsKey("rotation"))
            {
                var target=At(to,land.StormSurface(to)+1);
                var fallen=api.World.GetBlock(log.CodeWithVariants(["type","rotation"],["placed",axis]));
                if (fallen!=null && Math.Abs(target.Y-root)<=3 && CanReplace(target) &&
                    Read(target,Fluid).Id==0 && (Read(target).Id==0 || Landscape.Plant(Read(target))))
                {
                    Set(source,air,Solid);
                    Set(target,fallen,Solid);
                    Mark(e,source,TraceKind.WindDebris,day,log.Id);
                    e.Displaced++;
                    laid++;
                    continue;
                }
            }
            // A cliff, building or protected landing breaks the falling trunk into debris.
            clear=false;
            WindChange(e,source,log,air,wind,day);
        }
        if (laid>0) Mark(e,At(c,y-laid+1),TraceKind.FallingTrunk,day,topBlock.Id,laid);

        // The native axe starts at the stump and identifies the tree's own branches and leaf group.
        // Keep their original IDs so a later tick cannot strip a replacement block.
        foreach (var p in connected.Reverse())
        {
            var at=new Cell(p.X,p.Y,p.Z);
            if (!e.Contains(new(p.X,p.Z))) continue;
            var b=Read(at);
            if (TreeWood(b)==wood || b.BlockMaterial==EnumBlockMaterial.Leaves)
                e.Windfall.Enqueue(new(at,b.Id));
        }
    }

    void ClearWindfall(Episode e,Tornado wind,double day,int attempts)
    {
        for (int i=0;i<attempts && budget>0 && e.Windfall.TryDequeue(out var part);i++)
        {
            var c=new Column(part.At.X,part.At.Z);
            if (!e.Contains(c) || c.DistanceSq(wind.Center.X,wind.Center.Z)>wind.WindRadius*wind.WindRadius || !land.Loaded(c)) continue;
            var b=Read(part.At);
            if (b.Id==part.BlockId && (TreeWood(b)!=null || b.BlockMaterial==EnumBlockMaterial.Leaves))
                WindChange(e,part.At,b,api.World.Blocks[0],wind,day);
        }
    }
}
