using Vintagestory.API.Common;

namespace Cataclysm;

public sealed class CataclysmConfig
{
    public bool NaturalEvents { get; set; } = true;
    public bool ProtectClaims { get; set; } = true;
    public bool GenerateVolcanoes { get; set; } = true;
    public int PlayerActivityRadius { get; set; } = 160;
    public int BlockWritesPerSecond { get; set; } = 96;
    public int MaxActiveEvents { get; set; } = 16;
    public int[] RadiusByTier { get; set; } = [32, 72, 160, 448, 2048];
    public double LocalCooldownDays { get; set; } = 3;
    public double RegionalCooldownDays { get; set; } = 7;
    public double[] MajorCooldownSeasons { get; set; } = [1, 2, 4];
    public string[] DisabledDisasters { get; set; } = [];
    public double DurationMultiplier { get; set; } = 1;
    public int MajorAshRadius { get; set; } = 2048;
    public void Normalize()
    {
        if (RadiusByTier?.Length != 5) RadiusByTier = [32,72,160,448,2048];
        if (MajorCooldownSeasons?.Length != 3) MajorCooldownSeasons = [1,2,4];
        RadiusByTier = RadiusByTier.Select(n => Math.Clamp(n, 4, 8192)).ToArray();
        MajorCooldownSeasons = MajorCooldownSeasons.Select(n => Math.Clamp(n, 0, 100)).ToArray();
        LocalCooldownDays = Math.Clamp(LocalCooldownDays, 0, 10000);
        RegionalCooldownDays = Math.Clamp(RegionalCooldownDays, 0, 10000);
        BlockWritesPerSecond = Math.Clamp(BlockWritesPerSecond, 8, 4096);
        MaxActiveEvents = Math.Clamp(MaxActiveEvents, 1, 128);
        PlayerActivityRadius = Math.Clamp(PlayerActivityRadius, 32, 512);
        DurationMultiplier = Math.Clamp(DurationMultiplier, .02, 20);
        MajorAshRadius = Math.Clamp(MajorAshRadius, 32, 8192);
        DisabledDisasters ??= [];
    }
    public bool Enabled(Disaster d) => !DisabledDisasters.Contains(d.Code, StringComparer.OrdinalIgnoreCase);
    public int EventRadius(Hazard kind,int tier) => kind==Hazard.ViolentTornado
        ? Math.Min(8192,5*RadiusByTier[tier-1]) : RadiusByTier[tier-1];
    public double Cooldown(int tier, int daysPerMonth) => tier switch
    {
        1 => LocalCooldownDays, 2 => RegionalCooldownDays, _ => MajorCooldownSeasons[tier - 3] * 3 * daysPerMonth
    };
}

public readonly record struct Column(int X, int Z)
{
    public long DistanceSq(int x, int z) => (long)(X-x)*(X-x) + (long)(Z-z)*(Z-z);
    public Column Offset(int x, int z) => new(X+x, Z+z);
    public static readonly Column[] Neighbors = [new(1,0), new(0,1), new(-1,0), new(0,-1)];
}
public readonly record struct Cell(int X, int Y, int Z);
public readonly record struct WindfallBlock(Cell At,int BlockId);
public readonly record struct BombImpact(int X, int Y, int Z, int Size);
public sealed record Cover(Cell At, int Layer, string Previous, string Placed);
public sealed record History(int Id, int Root, Hazard Kind, Column Origin, double Day,int? Radius=null);

public sealed class Episode
{
    public int Id { get; set; }
    public int Root { get; set; }
    public Hazard Kind { get; set; }
    public Column Origin { get; set; }
    public int GroundY { get; set; }
    public int? TornadoGroundY { get; set; }
    public Queue<WindfallBlock> Windfall { get; set; } = new();
    public int Seed { get; set; }
    public int Tier { get; set; }
    public int Severity()=>Tier is >=1 and <=5 ? Tier:Catalog.Get(Kind).Tier;
    public int Radius { get; set; }
    public double Heading { get; set; }
    public double Start { get; set; }
    public double Onset { get; set; }
    public double Recede { get; set; }
    public double End { get; set; }
    public int Cursor { get; set; }
    public bool Initialized { get; set; }
    public Queue<Column> Front { get; set; } = new();
    public HashSet<Column> Visited { get; set; } = [];
    public HashSet<Hazard> Children { get; set; } = [];
    public List<Cover> Covers { get; set; } = [];
    public int CleanupIndex { get; set; }
    public int? RecoveryCoverCount { get; set; }
    public Column? SlideHead { get; set; }
    public LavaLake? CraterLake { get; set; }
    public List<long> Bombs { get; set; } = [];
    public Dictionary<long,int> BombSizes { get; set; } = [];
    public Queue<BombImpact> Impacts { get; set; } = new();
    public int Launched { get; set; }
    public double NextLaunch { get; set; }
    public HashSet<Column> Reached { get; set; } = [];
    public int ScorchIndex { get; set; }
    public int CraterIndex { get; set; }
    public int LakeSurvey { get; set; }
    public bool LakeFilled { get; set; }
    public Cell? DigAt { get; set; }
    public int DigBottom { get; set; }
    public List<EffectMark> Marks { get; set; } = [];
    public long LastMarkSequence { get; set; }
    public double EruptionPressure { get; set; }
    public int AshRadius { get; set; }
    public double NextBurst { get; set; }
    public int Bursts { get; set; }
    public int FissureLength { get; set; }
    public double NextSteamBlast { get; set; }
    public bool CaveFed { get; set; }
    public Column? WetAsh { get; set; }
    public bool Vented { get; set; }
    public int Displaced { get; set; }
    public Phase Stage(double day) => day < Onset ? Phase.Warning : day < Recede ? Phase.Active : day < End ? Phase.Recovery : Phase.Finished;
    public double Progress(double day) => Math.Clamp((day-Onset)/Math.Max(.00001,Recede-Onset),0,1);
    public bool Contains(Column c) => Origin.DistanceSq(c.X,c.Z) <= (long)Radius*Radius;
}
public sealed class LavaLake
{
    public int Level { get; set; }
    public bool Connected { get; set; }
    public Queue<Column> Front { get; set; } = new();
    public HashSet<Column> Seen { get; set; } = [];
}
public sealed class Region
{
    public double LastDay { get; set; } = -1;
    public double Pressure { get; set; }
    public double NextRoll { get; set; }
    public double NextStormRoll { get; set; }
    public Dictionary<int,double> Cooldowns { get; set; } = [];
    public Column? Vent { get; set; }
}
public sealed class WorldState
{
    public int Version { get; set; } = 1;
    public List<Cover> LegacyCovers { get; set; } = [];
    public int NextId { get; set; } = 1;
    public List<Episode> Events { get; set; } = [];
    public Dictionary<string,Region> Regions { get; set; } = [];
    public HashSet<Column> ConfirmedVolcanoes { get; set; } = [];
    public Dictionary<long,int> SummitHeights { get; set; } = [];
    public static long SummitKey(Column c)=>((long)c.X<<32)|(uint)c.Z;
    public List<History> History { get; set; } = [];
}

public sealed class Site
{
    public Column At;
    public int Y;
    public double Temperature, Rainfall, Wind, Heading, Slope;
    public Column? VentAt;
}

public static class Dynamics
{
    public static int Hash(int seed, int x, int z)
    {
        uint n = unchecked((uint)seed ^ (uint)x*0x9E3779B1u ^ (uint)z*0x85EBCA77u);
        n ^= n >> 16; n *= 0x7FEB352Du; n ^= n >> 15; n *= 0x846CA68Bu;
        return (int)((n ^ (n >> 16)) & 0x7fffffffu);
    }
    public static int Grid(int n, int width) => (int)Math.Floor(n/(double)width);
    public static string RegionKey(Column p) => $"{Grid(p.X,256)},{Grid(p.Z,256)}";
    public static void Observe(Region r, Site s, double day)
    {
        double elapsed = r.LastDay < 0 ? 0 : Math.Clamp(day-r.LastDay, 0, .25);
        r.LastDay = day;
        r.Vent = s.VentAt;
        if (s.VentAt.HasValue) r.Pressure = Math.Min(2, r.Pressure + elapsed*.24);
    }
    public static bool StormWeather(Site s) => s.Rainfall>=.45 && s.Wind>=.35 && s.Temperature>=6;
    public static bool Eligible(Hazard h, Site s, Region r) => h==Hazard.ViolentTornado ? StormWeather(s) : s.VentAt.HasValue && h switch
    {
        Hazard.Eruption => r.Pressure > 1.25,
        Hazard.VolcanicQuake => r.Pressure > .55,
        Hazard.GasLeak => r.Pressure > .32,
        _ => false
    };
    public static float WinterCooling(Column center, int radius, double onset, double recede, double end, double day, Column at)
    {
        if (day < onset || day >= end) return 0;
        double distance = Math.Sqrt(center.DistanceSq(at.X,at.Z));
        double spatial = Math.Clamp((radius-distance)/Math.Max(1,radius*.25),0,1);
        double time = day < recede ? Math.Clamp((day-onset)/Math.Max(.00001,(recede-onset)*.15),0,1)
                                  : Math.Clamp((end-day)/Math.Max(.00001,end-recede),0,1);
        return (float)(12*spatial*time);
    }
}
