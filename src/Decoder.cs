namespace ParallaxSignature;

public sealed record OreMatch(OreSignature Ore, int Rocks, bool InSystem, int? Expected = null);
public sealed record SharedMatch(string Type, int Signature, int Rocks, string[] Ores, bool InSystem);
public sealed record Decoded(int Value, List<OreMatch> Exact, List<OreMatch> Near, List<SharedMatch> Shared)
{
    public bool Plausible => Exact.Count > 0 || Shared.Count > 0;
}

/// <summary>
/// Même calcul que la page « Tournée de minage » du site : la signature affichée
/// = signature d'un rocher × nombre de rochers. Chaque minerai minable en
/// vaisseau a sa propre signature ; à pied et en véhicule, elle est commune.
/// </summary>
public static class Decoder
{
    private const int MaxRocks = 40;
    private const int NearMaxRocks = 15;
    private const double NearTolerance = 0.005;

    public static Decoded Decode(int value, IReadOnlyList<OreSignature> table, string starSystem)
    {
        bool InSys(OreSignature o) => string.IsNullOrEmpty(starSystem) || (o.Systems ?? Array.Empty<string>()).Contains(starSystem);
        var ship = table.Where(o => o.Type == "ship" && o.Signature > 0).ToList();

        var exact = new List<OreMatch>();
        foreach (var o in ship)
        {
            if (value % o.Signature != 0) continue;
            var rocks = value / o.Signature;
            if (rocks >= 1 && rocks <= MaxRocks) exact.Add(new OreMatch(o, rocks, InSys(o)));
        }

        var near = new List<OreMatch>();
        if (exact.Count == 0)
        {
            near = ship
                .Select(o => (o, rocks: (int)Math.Round(value / (double)o.Signature)))
                .Where(x => x.rocks >= 1 && x.rocks <= NearMaxRocks)
                .Select(x => (x.o, x.rocks, gap: Math.Abs(value - x.rocks * x.o.Signature) / (double)(x.rocks * x.o.Signature)))
                .Where(x => x.gap <= NearTolerance)
                .OrderBy(x => x.gap)
                .Take(3)
                .Select(x => new OreMatch(x.o, x.rocks, InSys(x.o), x.rocks * x.o.Signature))
                .ToList();
        }

        var shared = new List<SharedMatch>();
        foreach (var type in new[] { "vehicle", "hand" })
        {
            var list = table.Where(o => o.Type == type && o.Signature > 0).ToList();
            foreach (var sig in list.Select(o => o.Signature).Distinct())
            {
                if (value % sig != 0) continue;
                var rocks = value / sig;
                if (rocks < 1 || rocks > MaxRocks) continue;
                var ores = list.Where(o => o.Signature == sig).ToList();
                shared.Add(new SharedMatch(type, sig, rocks, ores.Select(o => o.Name).OrderBy(n => n).ToArray(), ores.Any(InSys)));
            }
        }

        exact = exact.OrderByDescending(m => m.InSystem).ThenBy(m => m.Rocks).ThenBy(m => m.Ore.Name).ToList();
        return new Decoded(value, exact, near, shared);
    }
}
