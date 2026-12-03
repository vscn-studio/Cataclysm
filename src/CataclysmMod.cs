using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
namespace Cataclysm;

public enum TraceKind { Dust = 0, Steam = 2, GroundCloud = 4, Gas = 5, Fall = 9, Burst = 10, Lightning, Fissure, Mud, WaterAsh, Melt, SteamBlast, Embers, Ignition, WindDebris, FallingTrunk }
[ProtoContract]
public sealed class EffectMark
{
    [ProtoMember(1)] public int X;
    [ProtoMember(2)] public int Y;
    [ProtoMember(3)] public int Z;
    [ProtoMember(4)] public TraceKind Kind;
    [ProtoMember(5)] public double Day;
    [ProtoMember(6)] public int BlockId;
    [ProtoMember(7)] public long Sequence;
    // The timestamp belongs to a single server session. Restored terrain marks still
    // describe a flow front, but their one-shot sounds and flashes have passed.
    [System.Text.Json.Serialization.JsonIgnore, ProtoMember(8)] public long EmittedAtMs;
    [ProtoMember(9)] public int TrunkLength;

    internal bool IsNew(long lastSequence, long serverTimeMs, int lifetimeMs) =>
        Sequence > lastSequence && EmittedAtMs > 0 && serverTimeMs >= EmittedAtMs &&
        serverTimeMs - EmittedAtMs <= lifetimeMs;
}
[ProtoContract]
public sealed class DisasterView
{
    [ProtoMember(1)] public int Id;
    [ProtoMember(2)] public int Kind;
    [ProtoMember(4)] public int Y;
    [ProtoMember(6)] public int Radius;
    [ProtoMember(8)] public double Heading;
    [ProtoMember(9)] public double Onset;
    [ProtoMember(10)] public double Recede;
    [ProtoMember(11)] public double End;
    [ProtoMember(12)] public int SourceX;
    [ProtoMember(13)] public int SourceZ;
    [ProtoMember(15)] public List<EffectMark> Marks { get; set; }=[];
    [ProtoMember(16)] public double Start;
    [ProtoMember(17)] public double Pressure;
    [ProtoMember(18)] public int Tier;
    [ProtoMember(19)] public int Seed;
    [ProtoMember(20)] public int AshRadius;
    [ProtoMember(21)] public List<long> Bombs { get; set; }=[];
    [ProtoMember(22)] public Dictionary<long,int> BombSizes { get; set; }=[];
}
[ProtoContract]
public sealed class DisasterSnapshot
{
    [ProtoMember(1)] public List<DisasterView> Events { get; set; }=[];
    [ProtoMember(2)] public bool ProtectClaims { get; set; }
    [ProtoMember(3)] public double ServerDay { get; set; }
    [ProtoMember(4)] public long ServerTimeMs { get; set; }
}
public sealed class CataclysmMod : ModSystem
{
    public DisasterServer? Server { get; private set; }
    DisasterClient? client;
    // GenRockStrataNew is .1, GenCaves is .3. Deposits run in the following pass.
    public override double ExecuteOrder() => .20;
    internal static bool Supported(Version? version) => version is { Major: 1, Minor: 23 };
    public override bool ShouldLoad(ICoreAPI api)
    {
        var version = typeof(ICoreAPI).Assembly.GetName().Version;
        if (Supported(version)) return true;
        api.Logger.Warning("Cataclysm requires Vintage Story 1.23.x (loaded API " + version + ").");
        return false;
    }
    public override void Start(ICoreAPI api)
    {
        api.Network.RegisterChannel("cataclysm").RegisterMessageType<DisasterSnapshot>();
    }
    public override void StartServerSide(ICoreServerAPI api)
    {
        var config=api.LoadModConfig<CataclysmConfig>("cataclysm.json") ?? new();
        config.Normalize();
        api.StoreModConfig(config,"cataclysm.json");
        Server=new(api,config,api.Network.GetChannel("cataclysm"));
    }
    public override void StartClientSide(ICoreClientAPI api)
    {
        client=new(api);
        api.Network.GetChannel("cataclysm").SetMessageHandler<DisasterSnapshot>(client.Receive);
    }
    public override void Dispose() { Server?.Dispose(); client?.Dispose(); }
}
