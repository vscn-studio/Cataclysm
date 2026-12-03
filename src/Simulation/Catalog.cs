namespace Cataclysm;

// Values are stored in worlds as well as in command histories.
public enum Hazard
{
    VolcanicQuake = 10, ViolentTornado = 11, Eruption = 34, LavaFlow = 35, Ashfall = 36, PyroclasticFlow = 37,
    VolcanicBombs = 38, GasLeak = 39, VolcanicWinter = 40, Caldera = 41, Lahar = 61
}

public enum Phase { Warning, Active, Recovery, Finished }
public sealed record Disaster(Hazard Id, string Code, int Tier, double Warning, double Duration, double Recovery);

public static class Catalog
{
    public static readonly Disaster[] All = [
        new(Hazard.VolcanicQuake, "volcanic-earthquake", 2, .10, .12, .3),
        new(Hazard.ViolentTornado, "violent-tornado", 2, .04, .16, .035),
        new(Hazard.Eruption, "volcanic-eruption", 3, .18, .38, 1),
        new(Hazard.LavaFlow, "lava-flow", 2, .08, .55, .8),
        new(Hazard.Ashfall, "ashfall", 2, .10, .7, .8),
        new(Hazard.PyroclasticFlow, "pyroclastic-flow", 3, .035, .12, .6),
        new(Hazard.VolcanicBombs, "volcanic-bombs", 2, .035, .2, .4),
        new(Hazard.GasLeak, "volcanic-gas", 1, .05, .4, .4),
        new(Hazard.VolcanicWinter, "volcanic-winter", 5, .4, 4, 2),
        new(Hazard.Caldera, "caldera-collapse", 4, .16, .34, 1),
        new(Hazard.Lahar, "lahar", 4, .015, .65, 2)
    ];
    static readonly Dictionary<Hazard, Disaster> byId = All.ToDictionary(d => d.Id);
    public static bool Contains(Hazard id) => byId.ContainsKey(id);
    public static Disaster Get(Hazard id) => byId[id];
    public static Disaster? Find(string code) => All.FirstOrDefault(d =>
        d.Code.Equals(code, StringComparison.OrdinalIgnoreCase) || ((int)d.Id).ToString() == code);
}
