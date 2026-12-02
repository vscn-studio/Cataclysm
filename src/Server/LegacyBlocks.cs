using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Cataclysm;

// A many-to-one /bir remap would reassign the world's existing vanilla block IDs.
// Keep the original palette intact and translate retired IDs when a column is loaded.
internal sealed class LegacyBlocks(ICoreServerAPI api) : IDisposable
{
    const string Marker="cataclysm:converted-0.3";
    readonly Dictionary<int,Block> retired=[];
    readonly Dictionary<string,string> names=api.Assets.Get(new AssetLocation("cataclysm:config/legacyblocks.json"))
        .ToObject<Dictionary<string,string>>();
    public string Translate(string code)=>names.GetValueOrDefault(code,code);
    public void Start()
    {
        foreach (var entry in names)
        {
            var old=api.World.GetBlock(new AssetLocation(entry.Key));
            if (old==null || old.Id==0 || old.Code.ToString()!=entry.Key) continue;
            retired.Add(old.Id,api.World.GetBlock(new AssetLocation(entry.Value))
                ?? throw new InvalidDataException("Unknown replacement "+entry.Value));
        }
        if (retired.Count==0) return;
        api.Logger.Notification("Cataclysm will convert {0} retired block IDs as their chunks load.",retired.Count);
        api.Event.ChunkColumnLoaded+=OnColumnLoaded;
        api.Event.PlayerNowPlaying+=ConvertPlayer;
        api.Event.OnEntityLoaded+=ConvertEntity;
    }
    void OnColumnLoaded(Vec2i coord,IWorldChunk[] chunks)
    {
        // In 1.23 this event fires before SupplyChunks puts the column in the world index.
        api.Event.EnqueueMainThreadTask(()=>
        {
            if (chunks.Length>0 && ReferenceEquals(api.World.BlockAccessor.GetChunk(coord.X,0,coord.Y),chunks[0]))
                ConvertColumn(coord,chunks);
        },"cataclysm-convert-column");
    }
    void ConvertColumn(Vec2i coord,IWorldChunk[] chunks)
    {
        if (chunks.Length==0) return;
        bool converted=chunks[0].MapChunk.GetModdata(Marker)!=null;
        var bulk=api.World.GetBlockAccessorBulkUpdate(true,true,false);
        int size=GlobalConstants.ChunkSize, changed=0;
        var ids=new List<int>();
        var wakes=new List<BlockPos>();
        for (int cy=0; cy<chunks.Length; cy++)
        {
            var chunk=chunks[cy];
            foreach (var container in chunk.BlockEntities.Values.OfType<IBlockEntityContainer>())
                if (container.Inventory!=null) ConvertInventory(container.Inventory);
            if (converted || chunk.Empty) continue;
            chunk.Unpack();
            ids.Clear();
            chunk.Data.FuzzyListBlockIds(ids);
            // FuzzyListBlockIds covers only solids in 1.23. Inspect the fluid layer independently.
            bool hasSolid=ids.Any(retired.ContainsKey);
            for (int i=0;i<chunk.Data.Length;i++)
            {
                int solid=hasSolid ? chunk.Data.GetBlockId(i,BlockLayersAccess.Solid) : 0;
                int fluid=chunk.Data.GetFluid(i);
                if (!retired.ContainsKey(solid) && !retired.ContainsKey(fluid)) continue;
                var p=new BlockPos(coord.X*size+i%size,cy*size+i/(size*size),coord.Y*size+i/size%size,0);
                if (retired.TryGetValue(solid,out var rock)) bulk.SetBlock(rock.Id,p,BlockLayersAccess.Solid);
                if (retired.TryGetValue(fluid,out var liquid))
                {
                    bulk.SetBlock(liquid.Id,p,BlockLayersAccess.Fluid);
                    if (liquid.BlockMaterial==EnumBlockMaterial.Lava) wakes.Add(p);
                }
                changed++;
            }
        }
        if (changed!=0)
        {
            bulk.Commit();
            foreach (var p in wakes) api.World.BlockAccessor.GetBlock(p,BlockLayersAccess.Fluid).OnNeighbourBlockChange(api.World,p,p.DownCopy());
        }
        if (!converted)
        {
            chunks[0].MapChunk.SetModdata(Marker,new byte[]{1});
            chunks[0].MapChunk.MarkDirty();
        }
    }
    ItemStack? Replacement(ItemStack old,Block replacement) =>
        replacement.Id==0 ? null : new ItemStack(replacement,old.StackSize){Attributes=old.Attributes.Clone()};
    void ConvertInventory(IInventory inventory)
    {
        foreach (var slot in inventory)
        {
            if (slot.Itemstack is not { Class: EnumItemClass.Block } held || !retired.TryGetValue(held.Id,out var block)) continue;
            slot.Itemstack=Replacement(held,block);
            slot.MarkDirty();
        }
    }
    void ConvertPlayer(IServerPlayer player)
    {
        foreach (var inventory in player.InventoryManager.Inventories.Values) ConvertInventory(inventory);
    }
    void ConvertEntity(Entity entity)
    {
        if (entity is not EntityItem item || item.Itemstack is not { Class: EnumItemClass.Block } held ||
            !retired.TryGetValue(held.Id,out var block)) return;
        if (block.Id==0) item.Die(EnumDespawnReason.Removed);
        else item.Itemstack=Replacement(held,block);
    }
    public void Dispose()
    {
        api.Event.ChunkColumnLoaded-=OnColumnLoaded;
        api.Event.PlayerNowPlaying-=ConvertPlayer;
        api.Event.OnEntityLoaded-=ConvertEntity;
    }
}
