using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Cataclysm;

public sealed partial class DisasterEffects
{
    static readonly Column[] craterColumns = (from z in Enumerable.Range(-48,97) from x in Enumerable.Range(-48,97)
        where x*x+z*z<=48*48 orderby x*x+z*z select new Column(x,z)).ToArray();

    static bool Frozen(Block block)=>block.BlockMaterial is EnumBlockMaterial.Ice or EnumBlockMaterial.Snow;
    int LavaBed(Column c)
    {
        int y=land.Ground(c);
        while (y>2)
        {
            var block=Read(At(c,y));
            if (block.Id!=0 && !Frozen(block) && !Landscape.Plant(block) && !Landscape.IsAsh(block)) break;
            y--;
        }
        return y;
    }
    // Feed only supported, connected cells. The vanilla liquid handles lateral spread,
    // light, temperature, ignition, water contact and the decay of un-fed branches.
    bool Feed(Episode e,Column c,int level,double day,bool insideLake=false)
    {
        var at=At(c,level);
        if (!CanChange(at) || budget<2) return false;
        // A seasonal snow layer or a glacier may cap the vent. Melt only the connected
        // frozen cover above this feeder, leaving banks, buildings and country rock intact.
        for (int y=level;y<api.World.BlockAccessor.MapSizeY-1 && budget>2;y++)
        {
            var cell=At(c,y);
            var material=Read(cell);
            var cover=Read(cell,Fluid);
            if (!Frozen(material) && !Frozen(cover)) break;
            if (Frozen(material) && !Write(e,cell,"game:air")) return false;
            if (Frozen(cover) && !Write(e,cell,"game:air",Fluid)) return false;
            Mark(e,cell,TraceKind.Steam,day);
        }
        var fluid=Read(at,Fluid);
        if (fluid.BlockMaterial==EnumBlockMaterial.Lava && fluid.LiquidLevel==7) return true;
        if (fluid.Id!=0 && fluid.BlockMaterial!=EnumBlockMaterial.Lava)
        {
            if (fluid.BlockMaterial==EnumBlockMaterial.Water) WaterContact(e,at,day);
            return false;
        }
        var below=at with {Y=level-1};
        if (!Read(below).SideSolid[BlockFacing.UP.Index] &&
            !(insideLake && Read(below,Fluid).BlockMaterial==EnumBlockMaterial.Lava)) return false;
        var solid=Read(at);
        if (solid.Id!=0 && (!(Landscape.Plant(solid) || Landscape.IsAsh(solid)) || !Write(e,at,"game:air"))) return false;
        // Already flowing cells cool back into air when the feeder expires.
        if (!Write(e,at,Melt,Fluid,true)) return false;
        Mark(e,at,TraceKind.Melt,day);
        if (fluid.Id!=0) e.Covers[^1]=e.Covers[^1] with {Previous="game:air"};
        e.Displaced++;
        IgniteEdge(e,c,level,1,day);
        foreach (var d in Column.Neighbors)
        {
            var next=c.Offset(d.X,d.Z);
            if (!Reach(e,next)) continue;
            if (Read(At(next,level),Fluid).BlockMaterial==EnumBlockMaterial.Water)
                WaterContact(e,At(next,level),day);
        }
        return true;
    }
    void FillCrater(Episode e,LavaLake lake,double day,int attempts)
    {
        for (int i=0;i<attempts && budget>3;i++)
        {
            if (!lake.Front.TryDequeue(out var c))
            {
                if (lake.Seen.Count>0)
                {
                    if (!lake.Connected) { lake.Seen.Clear(); return; }
                    if (lake.Level>=api.World.BlockAccessor.MapSizeY-2) return;
                    lake.Level++;
                }
                lake.Seen.Clear(); lake.Seen.Add(e.Origin); lake.Connected=false;
                c=e.Origin;
            }
            if (!Reach(e,c)) continue;
            int bed=LavaBed(c);
            if (bed>=lake.Level) continue;
            if (lake.Level>bed+1 && c!=e.Origin && Read(At(c,lake.Level-1),Fluid).Code.ToString()!=Melt)
            {
                // A connected shore with air underneath is a spillway into a lower valley.
                if (!Feed(e,c,bed+1,day)) continue;
                e.CraterLake=null; e.SlideHead=c; e.Reached.Add(c); Enqueue(e,c);
                return;
            }
            if (!Feed(e,c,lake.Level,day,true)) continue;
            lake.Connected=true;
            e.Reached.Add(c);
            if (e.Origin.DistanceSq(c.X,c.Z)>=18*18)
            {
                e.CraterLake=null;
                e.SlideHead=c;
                Enqueue(e,c);
                return;
            }
            foreach (var d in Column.Neighbors)
            {
                var n=c.Offset(d.X,d.Z);
                if (lake.Seen.Add(n)) lake.Front.Enqueue(n);
            }
        }
    }
    void Front(Episode e,double day)
    {
        if (!e.Front.TryDequeue(out var c)) return;
        if (!Reach(e,c)) { e.Front.Enqueue(c); return; }
        bool gas=e.Kind==Hazard.GasLeak, lava=e.Kind==Hazard.LavaFlow;
        int floor=lava ? LavaBed(c) : land.Ground(c);
        var p=At(c,floor+1);
        if (!CanChange(p) || gas && floor>e.GroundY+1) return;
        if (lava)
        {
            // Renew feeders a few blocks apart so the visible toe uses directional fluid levels.
            if ((c==e.Origin || c==e.SlideHead || e.Reached.Count%4==0) && !Feed(e,c,floor+1,day)) return;
        }
        else
        {
            if (!gas)
            {
                if (c==e.Origin || e.Reached.Count%8==0) IgniteEdge(e,c,floor+1,1,day);
                ScorchColumn(e,c,floor,10,false,day);
            }
            Mark(e,p,gas ? TraceKind.Gas : TraceKind.GroundCloud,day);
        }
        e.SlideHead=c;
        e.Reached.Add(c);
        bool rim=!gas && !lava && e.Origin.DistanceSq(c.X,c.Z)<18*18 && Volcanoes.GeneratedVent(api,e.Origin)==e.Origin;
        int climb=rim ? 4 : gas || lava ? 0 : 1;
        var next=Column.Neighbors.Select(d=>c.Offset(d.X,d.Z)).Where(n=>Reach(e,n) && !e.Visited.Contains(n))
            .Select(n=>(Where:n,Y:land.Ground(n))).Where(n=>n.Y<=floor+climb)
            .Where(n=>Read(At(n.Where,n.Y+1)).Replaceable>=6000 && Read(At(n.Where,n.Y+1),Fluid).BlockMaterial!=EnumBlockMaterial.Water)
            .OrderBy(n=>n.Y).ThenBy(n=>Dynamics.Hash(e.Seed,n.Where.X,n.Where.Z)).ToArray();
        if (next.Length==0) return;
        foreach (var n in next.Where(n=>rim || n.Y<=next[0].Y+(lava ? 0 : 1)).Take(gas ? 4 : lava ? 2 : 3))
            Enqueue(e,n.Where);
    }
    void AshStep(Episode e,AshFootprint footprint,double day,Random rng,int index)
    {
        double down=footprint.Length*rng.NextDouble(), across=(rng.NextDouble()*2-1)*footprint.HalfWidth(down);
        var c=e.Origin.Offset((int)(down*footprint.Cos-across*footprint.Sin),(int)(down*footprint.Sin+across*footprint.Cos));
        // Sample weather around distant observers as well as along the plume.
        if (index%2==1 && players.Length>0) c=players[rng.Next(players.Length)].Offset(rng.Next(-24,25),rng.Next(-24,25));
        if (footprint.Density(c.X,c.Z)<=0 || !Reach(e,c)) return;
        int y=land.Surface(c);
        if (!CanChange(At(c,y+1))) return;
        if (Read(At(c,y),Fluid).BlockMaterial==EnumBlockMaterial.Water)
        {
            Mark(e,At(c,y+1),TraceKind.WaterAsh,day);
            e.WetAsh ??= c;
            return;
        }
        bool rain=index%8==0 && api.ModLoader.GetModSystem<WeatherSystemBase>() is {} weather &&
            weather.GetPrecipitation(c.X,y+1,c.Z,day)>.12f && api.World.BlockAccessor.GetClimateAt(Pos(At(c,y))).Temperature>1;
        if (rain && !e.WetAsh.HasValue)
        {
            foreach (var d in Column.Neighbors)
            {
                var next=c.Offset(d.X,d.Z);
                if (!Reach(e,next)) continue;
                int surface=land.Surface(next);
                if (surface>y || Read(At(next,surface),Fluid).BlockMaterial!=EnumBlockMaterial.Water) continue;
                e.WetAsh=next;
                break;
            }
        }
    }
    void Tremor(Episode e,double day,Random rng)
    {
        var c=e.Origin.Offset(rng.Next(-14,15),rng.Next(-14,15));
        if (!Reach(e,c)) return;
        var p=At(c,land.Ground(c));
        var rock=Read(p);
        Mark(e,p,TraceKind.Dust,day,rock.Id);
        if (!rock.Code.Path.StartsWith("rock-") || !Column.Neighbors.Any(d=>
        {
            var n=c.Offset(d.X,d.Z);
            return Reach(e,n) && land.Ground(n)<p.Y-2;
        })) return;
        string gravel="game:gravel-"+rock.Variant["rock"];
        if (api.World.GetBlock(new AssetLocation(gravel))!=null && Write(e,p,gravel)) Mark(e,p,TraceKind.Fall,day,rock.Id);
    }
    void Basin(Episode e,double day)
    {
        if (e.DigAt==null)
        {
            if (e.CraterIndex>=craterColumns.Length) return;
            var offset=craterColumns[e.CraterIndex];
            double dist=Math.Sqrt(offset.DistanceSq(0,0));
            int radius=Math.Min(e.Radius,30);
            if (dist>radius*Math.Min(1,.16+1.6*e.Progress(day))) return;
            e.CraterIndex++;
            var c=e.Origin.Offset(offset.X,offset.Z);
            if (!Reach(e,c)) return;
            double angle=Math.Atan2(offset.Z,offset.X);
            double rim=radius*(.88+.08*Math.Sin(3*angle+e.Seed%17)+.04*Math.Cos(5*angle));
            int depth=(int)Math.Round(12*Math.Clamp(1-Math.Pow(dist/rim,3),0,1));
            if (depth==0) return;
            e.DigAt=At(c,land.Ground(c));
            e.DigBottom=Math.Max(2,e.DigAt.Value.Y-depth);
        }
        var cell=e.DigAt.Value;
        while (cell.Y>e.DigBottom && budget>2)
        {
            var b=Read(cell);
            if (b.Id!=0 && (!(Landscape.Terrain(b) || Frozen(b)) || !Write(e,cell,"game:air"))) break;
            if (b.Id!=0) { e.Displaced++; Mark(e,cell,TraceKind.Fall,day,b.Id); }
            cell=cell with {Y=cell.Y-1};
        }
        e.DigAt=budget<=2 && cell.Y>e.DigBottom ? cell : null;
    }
    bool TerrainFloor(Cell cell)
    {
        var block=Read(cell);
        return Landscape.Terrain(block) && !block.Code.Path.StartsWith("ore-") && block.SideSolid[BlockFacing.UP.Index];
    }

    internal void CollectCraterRain(Episode e,double day)
    {
        int y=land.Ground(e.Origin);
        var weather=api.ModLoader.GetModSystem<WeatherSystemBase>();
        if (weather==null || weather.GetPrecipitation(e.Origin.X,y+1,e.Origin.Z,day)<.15f ||
            api.World.BlockAccessor.GetClimateAt(Pos(At(e.Origin,y))).Temperature<1) return;
        FillRainPool(e);
    }

    internal void FillRainPool(Episode e)
    {
        // Only seed water in a closed catchment. The native water block handles the pool and its outlet.
        var low=e.Origin;
        int y=land.Ground(low);
        for (int step=0;step<24;step++)
        {
            var before=low;
            foreach (var d in Column.Neighbors)
            {
                var c=before.Offset(d.X,d.Z);
                if (!Reach(e,c)) return;
                int bed=land.Ground(c);
                if (bed<y) { low=c; y=bed; }
            }
            if (low==before) break;
            if (e.Origin.DistanceSq(low.X,low.Z)>12*12) return;
        }
        if (e.GroundY-y<3) return;
        var basin=new List<Column>{low};
        var seen=new HashSet<Column>{low};
        for (int i=0;i<basin.Count;i++)
        {
            foreach (var d in Column.Neighbors)
            {
                var c=basin[i].Offset(d.X,d.Z);
                if (!seen.Add(c)) continue;
                if (!Reach(e,c)) return;
                int bed=land.Ground(c);
                if (bed>y) continue;
                if (bed<y || e.Origin.DistanceSq(c.X,c.Z)>12*12 || basin.Count>=256) return;
                basin.Add(c);
            }
        }
        if (basin.Count<3) return;
        for (int n=0;n<8 && budget>2 && e.LakeSurvey<basin.Count;n++)
        {
            var c=basin[e.LakeSurvey++];
            var bottom=At(c,y);
            var cell=bottom with {Y=y+1};
            if (land.Surface(c)>cell.Y || !TerrainFloor(bottom) || Read(cell).Id!=0 || Read(cell,Fluid).Id!=0) continue;
            if (Column.Neighbors.Any(d=>Read(At(c.Offset(d.X,d.Z),y+1),Fluid).BlockMaterial==EnumBlockMaterial.Lava)) continue;
            Write(e,cell,"game:water-still-7",Fluid);
        }
        e.LakeFilled=e.LakeSurvey>=basin.Count;
    }
    void UpdateFlights(Episode e,double day,Random rng)
    {
        for (int pending=e.Impacts.Count;pending>0 && budget>=6;pending--)
        {
            var impact=e.Impacts.Dequeue();
            var at=new Cell(impact.X,impact.Y,impact.Z);
            int impactSize=impact.Size is >=1 and <=3 ? impact.Size : 2;
            var target=new Column(at.X,at.Z);
            if (!e.Contains(target)) continue;
            if (!Reach(e,target)) { e.Impacts.Enqueue(impact); continue; }
            if (!CanChange(at)) continue;
            Mark(e,at,TraceKind.Fall,day,Resolve(Basalt).Id);
            IgniteEdge(e,target,at.Y,impactSize,day);
            foreach (var d in craterColumns.TakeWhile(d=>d.DistanceSq(0,0)<=(impactSize-1)*(impactSize-1)))
            {
                var c=target.Offset(d.X,d.Z);
                if (!Reach(e,c)) continue;
                var p=At(c,land.Ground(c));
                if (Math.Abs(p.Y-at.Y)>2) continue;
                var rock=Read(p);
                if (!Landscape.Terrain(rock) || rock.Code.Path.StartsWith("ore-")) continue;
                if (d==default && impactSize==3 && TerrainFloor(p with {Y=p.Y-1}) && Write(e,p,"game:air"))
                {
                    Mark(e,p,TraceKind.Dust,day,rock.Id);
                    p=p with {Y=p.Y-1};
                }
                if (Write(e,p,d==default ? Basalt : "game:air")) Mark(e,p,TraceKind.Dust,day,rock.Id);
            }
        }
        e.Bombs.RemoveAll(id=>
        {
            if (api.World.GetEntityById(id)!=null) return false;
            e.BombSizes.Remove(id);
            return true;
        });
        if (day<e.NextLaunch || e.Bombs.Count>=8 || !Reach(e,e.Origin)) return;
        e.NextLaunch=day+(e.Recede-e.Onset)*.035;
        int y=land.Ground(e.Origin)+2;
        if (!CanChange(At(e.Origin,y))) return;
        var type=api.World.GetEntityType(new AssetLocation("game:thrownstone-basalt"));
        var stone=(EntityThrownStone)api.World.ClassRegistry.CreateEntity(type);
        stone.ProjectileStack=new ItemStack(api.World.GetItem(new AssetLocation("game:stone-basalt")));
        // A player can observe the vent beyond vanilla's short entity simulation range.
        // Keep a launched stone ticking for its flight, until the native impact destroys it.
        stone.AlwaysActive=true;
        stone.NonCollectible=true;
        stone.VerticalImpactBreakChance=stone.HorizontalImpactBreakChance=1;
        stone.ImpactParticleCount=12;
        int size=e.Launched%6==0 ? 3 : e.Launched%3==0 ? 2 : 1;
        stone.Damage=0;
        stone.Pos.SetPos(e.Origin.X+.5,y,e.Origin.Z+.5);
        double angle=rng.NextDouble()*Math.Tau, speed=.22+.40*rng.NextDouble();
        // Reduce launch height near the world ceiling.
        double clearance=Math.Max(0,api.World.BlockAccessor.MapSizeY-y-3);
        double lift=Math.Min(.62+.35*rng.NextDouble()+.20*(size-1),Math.Sqrt(clearance)*.12);
        stone.Pos.Motion.Set(speed*Math.Cos(angle),lift,speed*Math.Sin(angle));
        api.World.SpawnEntity(stone);
        e.Launched++;
        e.Bombs.Add(stone.EntityId);
        e.BombSizes[stone.EntityId]=size;
    }
}
