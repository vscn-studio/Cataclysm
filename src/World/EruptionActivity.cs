using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Cataclysm;

public sealed partial class DisasterEffects
{
    internal void Pulse(Episode e,EruptionProfile shape,double day)
    {
        if (day<e.NextBurst) return;
        var rng=new Random(Dynamics.Hash(e.Seed,++e.Bursts,34));
        bool blast=shape.Stage==EruptionStage.Blast;
        e.NextBurst=day+Math.Max(.0006,(e.Recede-e.Onset)*(blast ? .013 : .035)*(.8+.4*rng.NextDouble()));
        var vent=At(e.Origin,e.GroundY+2);
        Mark(e,vent,TraceKind.Burst,day);
        // Incandescent ejecta land on the upper flanks even when the crater itself is barren.
        for (int i=0;i<(blast ? 5 : 2) && budget>2;i++)
        {
            double angle=(i+rng.NextDouble())*Math.Tau/(blast ? 5 : 2);
            double range=(14+35*shape.Power)*(.6+.65*rng.NextDouble());
            var c=e.Origin.Offset((int)Math.Round(Math.Cos(angle)*range),(int)Math.Round(Math.Sin(angle)*range));
            if (!Reach(e,c)) continue;
            int floor=land.Ground(c);
            var surface=At(c,floor+1);
            if (!CanChange(surface) || Read(surface,Fluid).Id!=0) continue;
            Mark(e,surface,TraceKind.Embers,day);
            if (!BurnFuel(e,surface,true,day)) IgniteEdge(e,c,floor+1,1,day);
        }
        if (shape.Power>.65 && (blast || rng.Next(3)==0))
        {
            double along=shape.Breadth*(.2+.7*rng.NextDouble()), across=shape.Breadth*(rng.NextDouble()-.5);
            var cloud=e.Origin.Offset((int)(along*Math.Cos(e.Heading)-across*Math.Sin(e.Heading)),
                (int)(along*Math.Sin(e.Heading)+across*Math.Cos(e.Heading)));
            Mark(e,At(cloud,e.GroundY+(int)(shape.Height*(.77+.2*rng.NextDouble()))),TraceKind.Lightning,day);
        }
    }
    internal void Fissure(Episode e,EruptionProfile shape,double day)
    {
        int length=(int)((shape.Stage switch { EruptionStage.Unrest=>2,EruptionStage.Venting=>7,_=>18 })*(1+shape.Power));
        if (e.FissureLength>=length) return;
        int i=e.FissureLength++;
        double angle=(e.Seed%360)*Math.PI/180, step=(i/2+1)*(i%2==0 ? 1 : -1);
        double bend=1.7*Math.Sin(step*.24);
        var c=e.Origin.Offset((int)Math.Round(step*Math.Cos(angle)-bend*Math.Sin(angle)),
            (int)Math.Round(step*Math.Sin(angle)+bend*Math.Cos(angle)));
        if (!Reach(e,c)) return;
        int y=land.Ground(c);
        for (int j=0;j<4;j++)
        {
            var shore=c.Offset((i+j*3)%9-4,(i*3+j)%9-4);
            if (!Reach(e,shore)) continue;
            var spring=At(shore,land.Surface(shore));
            if (Read(spring,Fluid).Code.Path=="water-still-7" && Write(e,spring,"game:boilingwater-still-7",Fluid,true))
                Mark(e,spring,TraceKind.Steam,day);
        }
        var bed=At(c,y);
        if (Math.Abs(y-e.GroundY)>16 || !Landscape.Terrain(Read(bed)) || Read(bed).Code.Path.StartsWith("ore-") ||
            !Write(e,bed,"game:air")) return;
        Mark(e,bed,TraceKind.Fissure,day);
        if (!e.CaveFed && shape.Stage==EruptionStage.Blast) Intrude(e,c,y,day);
        if (shape.Stage!=EruptionStage.Unrest && (i%4==0 || shape.Stage==EruptionStage.Blast && i%3==0)) Feed(e,c,y,day);
        if (i%5==0)
        {
            var host=Read(bed with {Y=y-1});
            if (host.Code.Path.StartsWith("rock-") && api.World.GetBlock(new AssetLocation("game:ore-sulfur-"+host.Variant["rock"])) is {} ore)
                Write(e,bed with {Y=y-1},ore.Code.ToString());
        }
        if (i%6!=0) return;
        var pos=new Vec3d(c.X+.5,y+1,c.Z+.5);
        foreach (var animal in api.World.GetEntitiesAround(pos,28,18,a=>a is EntityAgent and not EntityPlayer && a.Alive).Take(8))
            animal.GetBehavior<EntityBehaviorTaskAI>()?.PathTraverser?.FleeFrom(pos,.025f,26,null,null,searchDepth:200);
    }
    void Intrude(Episode e,Column c,int ground,double day)
    {
        // Find the first floor of a pre-existing tube directly beneath the opened fissure.
        for (int h=ground-3;h>=Math.Max(3,ground-18);h--)
        {
            var at=At(c,h);
            if (Read(at).Id!=0 || Read(at,Fluid).Id!=0) continue;
            if (Read(at with {Y=h-1}).SideSolid[BlockFacing.UP.Index])
            {
                e.CaveFed=Feed(e,c,h,day);
                return;
            }
        }
    }
    void WaterContact(Episode e,Cell water,double day)
    {
        Mark(e,water,TraceKind.Steam,day);
        if (day<e.NextSteamBlast || !CanChange(water)) return;
        e.NextSteamBlast=day+.006;
        Mark(e,water,TraceKind.SteamBlast,day,Resolve(Basalt).Id);
    }
    void LaharStep(Episode e,double day)
    {
        var c=e.Front.Dequeue();
        if (!Reach(e,c)) { e.Front.Enqueue(c); return; }
        int bed=land.Ground(c);
        var floor=At(c,bed);
        if (!CanChange(floor)) return;
        // Route the water and debris before the sediment raises its bed.
        var next=Column.Neighbors.Select(d=>c.Offset(d.X,d.Z))
            .Where(n=>e.Contains(n) && !e.Visited.Contains(n) && land.Loaded(n))
            .Select(n=>(Column:n,Depth:land.Ground(n),Wet:land.Block(n,land.Surface(n),Fluid).BlockMaterial==EnumBlockMaterial.Water))
            .Where(n=>n.Depth<=bed).OrderBy(n=>n.Depth).ThenByDescending(n=>n.Wet)
            .ThenByDescending(n=>e.Origin.DistanceSq(n.Column.X,n.Column.Z)).ToArray();
        if (next.Length>0)
            foreach (var n in next.Where(n=>n.Depth==next[0].Depth).Take(e.Reached.Count%7==0 ? 2 : 1)) Enqueue(e,n.Column);
        e.Reached.Add(c); e.SlideHead=c;
        var surface=At(c,bed+1);
        var cover=Read(surface);
        if (Landscape.Plant(cover) || Landscape.IsAsh(cover)) Write(e,surface,"game:air");
        bool wet=Read(surface,Fluid).BlockMaterial==EnumBlockMaterial.Water;
        if (wet || next.Length==0)
        {
            if (Read(surface).Id==0 && Read(floor).SideSolid[BlockFacing.UP.Index] && (!wet || Write(e,surface,"game:air",Fluid)))
                Write(e,surface,"game:muddygravel");
        }
        else if (Landscape.Terrain(Read(floor)) && !Read(floor).Code.Path.StartsWith("ore-")) Write(e,floor,"game:muddygravel");
        int flowY=bed+1;
        while (flowY<api.World.BlockAccessor.MapSizeY-2 && Read(At(c,flowY+1),Fluid).BlockMaterial==EnumBlockMaterial.Water) flowY++;
        Mark(e,At(c,flowY),TraceKind.Mud,day,Resolve("game:muddygravel").Id);
    }
}
