using System.Globalization;
using System.Text.Json;

namespace ParallaxSignature;

public enum ResultKind { Good, Warn, Info }

/// <summary>Un résultat prêt à afficher (bandeau en jeu, fenêtre, historique).</summary>
public sealed record ResultView(
    string Title, List<string> Lines, string? Note, ResultKind Kind,
    int? Value, string? OreName, int? Rocks, DateTime At, string Source);

public sealed record RefineryEntry(string Message, DateTime At);

/// <summary>Transforme un nombre lu en texte clair : même logique pour le jeu et la fenêtre.</summary>
public static class Presenter
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    public static string N(int v) => v.ToString("N0", Fr);
    private static string Sys(OreSignature o) => o.Systems is { Length: > 0 } s ? string.Join(", ", s) : "—";

    public static ResultView Describe(int? value, int votes, int tries, string starSystem, string source, string? prefix = null,
        int? raw = null, int[]? alternatives = null)
    {
        var now = DateTime.Now;
        string T(string t) => prefix == null ? t : $"{prefix} · {t}";

        if (value is not { } v)
            return new ResultView(T("Aucun nombre lu"),
                new() { "Vérifiez que la signature est affichée", "et que la zone ciblée l’entoure bien." },
                null, ResultKind.Warn, null, null, null, now, source);

        var unsure = source == "jeu" && votes < 3 ? $"Lecture incertaine ({votes}/{tries} lectures d’accord) : vérifiez le nombre." : null;
        var d = Decoder.Decode(v, SignatureData.Current, starSystem);
        var read = $"lu : {N(v)}";

        // Débris de récupération (salvage) : tous les multiples de 2 000
        if (d.Debris is int pieces)
        {
            var lines = new List<string> { $"{N(Decoder.DebrisSignature)} par débris · {read}" };
            foreach (var o in d.Exact.Take(2))
                lines.Add($"ou {o.Rocks} × {o.Ore.Name} (rochers)");
            foreach (var s in d.Shared.Take(1))
                lines.Add($"ou {(s.Type == "hand" ? "à pied" : "en véhicule")} : {s.Rocks} rocher{(s.Rocks > 1 ? "s" : "")}");
            foreach (var a in alternatives ?? Array.Empty<int>())
            {
                var da = Decoder.Decode(a, SignatureData.Current, starSystem);
                if (da.Exact.Count > 0) lines.Add($"ou {da.Exact[0].Rocks} × {da.Exact[0].Ore.Name} ({N(a)})");
            }
            var note = alternatives is { Length: > 0 } || raw is int ? $"Chiffres peu lisibles{(raw is int rd ? $" (lu {N(rd)})" : "")} : vérifiez le nombre." : unsure;
            return new ResultView(T($"{pieces} débris (salvage)"), lines, note,
                note == null ? ResultKind.Good : ResultKind.Warn, v, "Débris", pieces, now, source);
        }

        // Chiffres peu lisibles : plusieurs minerais possibles
        if (alternatives is { Length: > 0 } && d.Exact.Count > 0)
        {
            var m0 = d.Exact[0];
            var lines = new List<string> { $"{N(v)} · {Sys(m0.Ore)}" };
            foreach (var a in alternatives)
            {
                var da = Decoder.Decode(a, SignatureData.Current, starSystem);
                if (da.Debris is int dp) lines.Add($"ou {dp} débris de salvage ({N(a)})");
                else if (da.Exact.Count > 0) lines.Add($"ou {da.Exact[0].Rocks} × {da.Exact[0].Ore.Name} ({N(a)})");
            }
            return new ResultView(T($"{m0.Rocks} × {m0.Ore.Name} ?"), lines,
                $"Chiffres peu lisibles{(raw is int r0 ? $" (lu {N(r0)})" : "")} : regardez le nombre à l’écran pour choisir.",
                ResultKind.Warn, v, m0.Ore.Name, m0.Rocks, now, source);
        }
        if (raw is int r1 && r1 != v)
            unsure = $"Lu {N(r1)}, corrigé en {N(v)} (chiffre peu lisible) : vérifiez le nombre.";

        if (d.Exact.Count > 0)
        {
            var m = d.Exact[0];
            var lines = new List<string> { $"{N(m.Ore.Signature)} par rocher · {Sys(m.Ore)} · {read}" };
            foreach (var o in d.Exact.Skip(1).Take(2))
                lines.Add($"ou {o.Rocks} × {o.Ore.Name} ({Sys(o.Ore)}){(o.InSystem ? "" : " · pas dans votre système")}");
            var note = !m.InSystem ? "Ce minerai n’est pas dans le système choisi." : unsure;
            return new ResultView(T($"{m.Rocks} × {m.Ore.Name}"), lines, note,
                m.InSystem && unsure == null ? ResultKind.Good : ResultKind.Warn, v, m.Ore.Name, m.Rocks, now, source);
        }
        if (d.Shared.Count > 0)
        {
            var s = d.Shared[0];
            return new ResultView(T($"{(s.Type == "hand" ? "À pied" : "En véhicule")} : {s.Rocks} rocher{(s.Rocks > 1 ? "s" : "")}"),
                new() { string.Join(", ", s.Ores), $"même signature ({N(s.Signature)}) : minerai non identifiable · {read}" },
                unsure, ResultKind.Info, v, null, s.Rocks, now, source);
        }
        if (d.Near.Count > 0)
        {
            var n = d.Near[0];
            return new ResultView(T($"≈ {n.Rocks} × {n.Ore.Name} ?"),
                new() { $"{read}, attendu {N(n.Expected ?? 0)} · {Sys(n.Ore)}" },
                "Le nombre est proche mais pas exact : vérifiez-le.", ResultKind.Warn, v, n.Ore.Name, n.Rocks, now, source);
        }
        return new ResultView(T($"Lu : {N(v)}"),
            new() { "Aucun minerai ne correspond à ce nombre.", "Plusieurs signaux mélangés, ou nombre mal lu ?" },
            unsure, ResultKind.Warn, v, null, null, now, source);
    }
}

/// <summary>Derniers résultats (texte seulement, jamais d'image), gardés entre deux lancements.</summary>
public static class History
{
    private static string FilePath => Path.Combine(Settings.Folder, "historique.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };
    public static List<ResultView> Items { get; private set; } = new();

    public static void Load()
    {
        try
        {
            if (File.Exists(FilePath)) Items = JsonSerializer.Deserialize<List<ResultView>>(File.ReadAllText(FilePath)) ?? new();
        }
        catch { Items = new(); }
    }

    public static void Add(ResultView r)
    {
        Items.Insert(0, r);
        if (Items.Count > 60) Items.RemoveRange(60, Items.Count - 60);
        Save();
    }

    public static void Clear()
    {
        Items.Clear();
        Save();
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Items, Json));
        }
        catch { /* sans importance */ }
    }
}
