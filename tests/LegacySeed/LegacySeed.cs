using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace CataclysmChecks;
public sealed class LegacySeed : ModSystem
{
    public override void StartServerSide(ICoreServerAPI api)
    {
        string path=GamePaths.DataPath;
        if (!File.Exists(Path.Combine(path,"SEED-OLD-VOLCANO-TEST"))) return;
        api.Event.ServerRunPhase(EnumServerRunPhase.RunGame,()=>api.Event.RegisterCallback(_=>
        {
            var spawn=api.World.DefaultSpawnPosition.AsBlockPos;
            int cx=spawn.X/32, cz=spawn.Z/32;
            api.WorldManager.LoadChunkColumnPriority(cx-1,cz-1,cx+1,cz+1,new ChunkLoadOptions{KeepLoaded=true,OnLoaded=()=>
            api.Event.EnqueueMainThreadTask(()=>
            {
                try
                {
                    string[] old=["cataclysm:seismograph","cataclysm:hotbasalt","cataclysm:ash","cataclysm:ashdeposit-4",
                        "cataclysm:moltenlava","cataclysm:channelwater","cataclysm:scorchedwood","game:rock-basalt"];
                    int y=api.World.BlockAccessor.MapSizeY-15;
                    var bulk=api.World.GetBlockAccessorBulkUpdate(true,true,false);
                    for (int i=0;i<old.Length;i++)
                    {
                        var p=new BlockPos(cx*32+i+8,y,cz*32+8,0);
                        bulk.SetBlock(api.World.GetBlock(new AssetLocation("game:rock-granite")).Id,p.DownCopy(),BlockLayersAccess.Solid);
                        bulk.SetBlock(0,p,BlockLayersAccess.Solid);
                        bulk.SetBlock(0,p,BlockLayersAccess.Fluid);
                        bulk.SetBlock(api.World.GetBlock(new AssetLocation(old[i])).Id,p,i is 4 or 5 ? BlockLayersAccess.Fluid : BlockLayersAccess.Solid);
                    }
                    bulk.Commit();
                    api.ChatCommands.ExecuteUnparsed("/cataclysm start supernatural-fog",new(){Caller=Caller.FromConsole()});
                    api.ChatCommands.ExecuteUnparsed("/cataclysm start volcanic-earthquake",new(){Caller=Caller.FromConsole()});
                    File.WriteAllText(Path.Combine(path,"old-blocks.txt"),string.Join("\n",old));
                }
                catch (Exception ex) { File.WriteAllText(Path.Combine(path,"failure.txt"),ex.ToString()); }
                api.Event.RegisterCallback(_=>api.Server.ShutDown(),300);
            },"place-old-objects")});
        },200));
    }
}
