using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Cataclysm;

public sealed partial class DisasterEffects(ICoreServerAPI api, Landscape land, CataclysmConfig config)
{
    const int Solid = BlockLayersAccess.Solid, Fluid = BlockLayersAccess.Fluid;
    internal const string Melt = "game:lava-still-7", Basalt = "game:rock-basalt";
    readonly IBulkBlockAccessor bulk = api.World.GetBlockAccessorBulkUpdate(true,true,false);
    readonly Dictionary<string,Block> palette = [];
    readonly HashSet<Cell> fluidUpdates = [];
    readonly Dictionary<Cell,(Cell Fuel,Episode Source,double Day)> ignitions=[];
    Column[] players = [];
    Column[] observedVents = [];
    int budget, written;
    long stepTimeMs;
    public void Begin(Column[] online,Column[]? vents=null)
    {
        stepTimeMs = Math.Max(1, api.World.ElapsedMilliseconds);
        players = online;
        observedVents = vents ?? [];
        budget = config.BlockWritesPerSecond;
        bulk.ReadFromStagedByDefault = true;
    }
    public void Commit()
    {
        if (written==0 && ignitions.Count==0 && completedCraters.Count==0) return;
        if (written>0) bulk.Commit();
        written=0;
        foreach (var drop in windDrops)
            api.World.SpawnItemEntity(drop.Stack,drop.Position,drop.Motion);
        windDrops.Clear();
        foreach (var cell in fluidUpdates)
        {
            var p = Pos(cell);
            // Bulk placement alone does not run FiniteSpreadingLiquid's placement hook.
            var block = api.World.BlockAccessor.GetBlock(p,Fluid);
            if (block.BlockMaterial == EnumBlockMaterial.Lava) block.OnNeighbourBlockChange(api.World,p,p.DownCopy());
            api.World.BlockAccessor.TriggerNeighbourBlockUpdate(p);
        }
        fluidUpdates.Clear();
        var blocks=api.World.BlockAccessor;
        foreach (var (fire,ignition) in ignitions)
        {
            var p=Pos(fire);
            var f=Pos(ignition.Fuel);
            // Lava and other fronts may have reached either cell in this batch.
            if (blocks.GetBlock(p,Solid).Id!=0 || blocks.GetBlock(p,Fluid).Id!=0 || blocks.GetBlock(f,Fluid).Id!=0 ||
                blocks.GetBlock(f,Solid).GetCombustibleProperties(api.World,null,f) is not {BurnDuration: >0}) continue;
            blocks.SetBlock(Resolve("game:fire").Id,p,Solid);
            var burning=blocks.GetBlockEntity(p)?.GetBehavior<BEBehaviorBurning>();
            burning?.OnFirePlaced(p,f,null);
            if (burning?.IsBurning==true) Mark(ignition.Source,fire,TraceKind.Ignition,ignition.Day);
        }
        ignitions.Clear();
        foreach (var map in completedCraters)
        {
            map.SetModdata(Volcanoes.CraterSurfaceMarker,new byte[]{1});
            map.MarkDirty();
        }
        completedCraters.Clear();
    }
    public bool Nearby(Column c) => players.Any(p => p.DistanceSq(c.X,c.Z) <= (long)config.PlayerActivityRadius*config.PlayerActivityRadius)
        || observedVents.Any(p=>p.DistanceSq(c.X,c.Z)<=72*72);
    static BlockPos Pos(Cell c) => new(c.X,c.Y,c.Z,0);
    static Cell At(Column c,int y) => new(c.X,y,c.Z);
    bool Reach(Episode e, Column c) => e.Contains(c) && Nearby(c) && land.Loaded(c);
    bool CanChange(Cell c) => Nearby(new(c.X,c.Z)) && CanReplace(c);
    bool CanReplace(Cell c,bool allowFarmland=false)
    {
        if (c.Y < 2 || c.Y >= api.World.BlockAccessor.MapSizeY-1) return false;
        var p = Pos(c);
        if (api.World.BlockAccessor.GetChunkAtBlockPos(p)==null) return false;
        var entity=api.World.BlockAccessor.GetBlockEntity(p);
        if (entity!=null && entity.Block.Code.ToString()!="game:tallgrass-eaten-free" &&
            !(allowFarmland && entity is BlockEntityFarmland)) return false;
        if (!config.ProtectClaims) return true;
        return api.World.Claims.Get(p) is not {Length: >0} &&
            !BlockFacing.ALLFACES.Any(face => api.World.Claims.Get(p.AddCopy(face)) is {Length: >0});
    }
    Block Resolve(string code)
    {
        if (!palette.TryGetValue(code,out var b))
            palette[code] = b = api.World.GetBlock(new AssetLocation(code)) ?? throw new InvalidDataException("Missing block "+code);
        return b;
    }
    Block Read(Cell c,int layer=Solid) => bulk.GetBlock(Pos(c),layer);
    void Set(Cell c,Block block,int layer)
    {
        bulk.SetBlock(block.Id,Pos(c),layer);
        if (layer==Fluid) fluidUpdates.Add(c);
        written++;
        budget--;
    }
    bool Write(Episode e,Cell c,string code,int layer=Solid,bool temporary=false)
    {
        if (budget<=0 || !e.Contains(new(c.X,c.Z)) || !CanChange(c) || temporary && e.Covers.Count>=4096) return false;
        var old = Read(c,layer);
        var next = Resolve(code);
        if (old.Id==next.Id || old.BlockMaterial==EnumBlockMaterial.Mantle) return false;
        if (temporary) e.Covers.Add(new(c,layer,old.Code.ToString(),code));
        Set(c,next,layer);
        return true;
    }
    internal void Recover(List<Cover> covers, ref int index,int attempts)
    {
        for (int i=0; i<attempts && covers.Count>0 && budget>=2; i++)
        {
            index %= covers.Count;
            var cover = covers[index];
            var c = cover.At;
            if (!Nearby(new(c.X,c.Z)) || api.World.BlockAccessor.GetChunkAtBlockPos(Pos(c))==null)
            { index++; continue; }
            var current=Read(c,cover.Layer);
            bool source=cover.Layer==Fluid && cover.Placed==Melt && current.BlockMaterial==EnumBlockMaterial.Lava && current.LiquidLevel==7;
            if (source || current.Code.ToString()==cover.Placed)
            {
                if (!CanChange(c)) { index++; continue; }
                var previous = api.World.GetBlock(new AssetLocation(cover.Previous));
                if (previous!=null && previous.Code.ToString()!=cover.Placed)
                {
                    Set(c,previous,cover.Layer);
                    if (cover.Placed==Melt && cover.Layer==Fluid && previous.Id==0 && Read(c).Id==0 &&
                        Read(c with {Y=c.Y-1}).SideSolid[BlockFacing.UP.Index])
                        Set(c,Resolve(Basalt),Solid);
                }
            }
            covers[index]=covers[^1];
            covers.RemoveAt(covers.Count-1);
        }
    }
    public void Recover(Episode e,double day)
    {
        e.RecoveryCoverCount ??= e.Covers.Count;
        double fraction = Math.Clamp((e.End-day)/Math.Max(.00001,e.End-e.Recede),0,1);
        int count = Math.Clamp(e.Covers.Count-(int)(fraction*e.RecoveryCoverCount.Value),0,48);
        int cursor = e.CleanupIndex;
        Recover(e.Covers, ref cursor,count);
        e.CleanupIndex = cursor;
    }
    void Mark(Episode e,Cell p,TraceKind kind,double day,int block=0,int trunkLength=0)
    {
        if (e.Marks.Any(m => m.Kind==kind && m.EmittedAtMs==stepTimeMs && Math.Abs(m.X-p.X)+Math.Abs(m.Z-p.Z)<4)) return;
        if (e.Marks.Count>=32) e.Marks.RemoveAt(0);
        e.Marks.Add(new(){X=p.X,Y=p.Y,Z=p.Z,Kind=kind,Day=day,BlockId=block,
            Sequence=++e.LastMarkSequence,EmittedAtMs=stepTimeMs,TrunkLength=trunkLength});
    }
    static void Enqueue(Episode e,Column c)
    {
        if (e.Visited.Count<8192 && e.Contains(c) && e.Visited.Add(c)) e.Front.Enqueue(c);
    }
    public void Step(Episode e,double day,int iterations)
    {
        var rng = new Random(Dynamics.Hash(e.Seed,e.Cursor++,0));
        if (e.Kind==Hazard.ViolentTornado)
        {
            if (e.Stage(day)==Phase.Active) TornadoStep(e,day,iterations,rng);
            return;
        }
        if (!e.Initialized)
        {
            if (e.Kind!=Hazard.Ashfall && !Reach(e,e.Origin)) return;
            e.Initialized=true;
            if (e.Kind==Hazard.LavaFlow && Volcanoes.GeneratedVent(api,e.Origin)==e.Origin)
                e.CraterLake=new(){Level=LavaBed(e.Origin)+1};
            else if (e.Kind is Hazard.LavaFlow or Hazard.PyroclasticFlow or Hazard.GasLeak or Hazard.Lahar) Enqueue(e,e.Origin);
        }
        switch (e.Kind)
        {
            case Hazard.Eruption:
                if (Reach(e,e.Origin))
                {
                    Feed(e,e.Origin,LavaBed(e.Origin)+1,day);
                    ScorchVent(e,day,iterations);
                }
                break;
            case Hazard.LavaFlow:
                if (e.CraterLake is LavaLake lake) FillCrater(e,lake,day,iterations);
                else for (int i=0;i<2 && budget>2;i++) Front(e,day);
                break;
            case Hazard.VolcanicQuake: Tremor(e,day,rng); break;
            case Hazard.VolcanicBombs: UpdateFlights(e,day,rng); break;
            case Hazard.Ashfall:
                var footprint=new AshFootprint(e.Origin,e.Radius,e.Heading,e.Progress(day));
                for (int i=0;i<iterations && budget>2;i++) AshStep(e,footprint,day,rng,i);
                break;
            case Hazard.Lahar:
                for (int i=0,n=Math.Min(iterations,16);i<n && budget>2 && e.Front.Count>0;i++) LaharStep(e,day);
                break;
            case Hazard.PyroclasticFlow: case Hazard.GasLeak:
                for (int i=0;i<iterations && budget>2;i++) Front(e,day);
                if (e.Kind==Hazard.GasLeak && e.Front.Count==0 && e.Reached.Count>0)
                {
                    var pocket=e.Reached.ElementAt(rng.Next(e.Reached.Count));
                    if (Reach(e,pocket)) Mark(e,At(pocket,land.Ground(pocket)+1),TraceKind.Gas,day);
                    if (Reach(e,e.Origin)) Mark(e,At(e.Origin,land.Ground(e.Origin)+1),TraceKind.Gas,day);
                }
                break;
            case Hazard.Caldera:
                for (int i=0;i<iterations && budget>2;i++) Basin(e,day);
                break;
        }
    }
}
