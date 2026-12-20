using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ParallaxSignature;

/// <summary>Ce que le panneau RESULTS du scanner de minage affiche pour un caillou.</summary>
public sealed record RockMaterial(string Name, double Percent, int? Quality);
public sealed record RockReading(int? Mass, double? Scu, bool ScuEstimated, List<RockMaterial> Materials, double? Resistance = null, double? Instability = null);

/// <summary>Lecture du panneau RESULTS (texte rendu par le lecteur de Windows).</summary>
public static class RockParser
{
    // Le jeu barre ses zéros : le lecteur les prend souvent pour @, Ø, O ou 8.
    // Le jeu barre ses zéros : le lecteur les prend souvent pour @, Ø, O ou 8.
    // En français, chaque ligne montre aussi le prix du jeu « (2672AUEC/SCU) » : on le retire.
    private static readonly Regex InlinePrice = new(@"\(\s*[0-9.,]+\s*A?UEC[^)\d]*\)?", RegexOptions.IgnoreCase);
    private static string Clean(string s) => InlinePrice.Replace(s.Replace('@', '0').Replace('Ø', '0').Replace('ø', '0').Replace('°', '0'), " ");

    private static readonly Regex MassRe = new(@"MAS+E?\W*([0-9OoQ@]{1,6})", RegexOptions.IgnoreCase);
    // « RES: 22% » / « INST: 35.70 » (en français « RÉS. », « INST. »)
    private static readonly Regex ResLineRe = new(@"^\W*R[EÉ]S(?:ISTANCE)?\b", RegexOptions.IgnoreCase);
    private static readonly Regex InstLineRe = new(@"^\W*INST(?:AB[A-ZÉ]*)?\b", RegexOptions.IgnoreCase);
    private static readonly Regex PercentRe = new(@"([0-9]{1,3}(?:[.,][0-9]{1,2})?)\s*%");
    private static readonly Regex NumberRe = new(@"[0-9]+(?:[.,][0-9]+)?");
    private sealed record Row(int Text, double Pct, string Name, int? Q);

    private static bool OneCharApart(double a, double b)
    {
        var x = a.ToString("0.00", CultureInfo.InvariantCulture);
        var y = b.ToString("0.00", CultureInfo.InvariantCulture);
        return x.Length == y.Length && x.Zip(y).Count(p => p.First != p.Second) == 1;
    }
    /// <summary>Le scanner n'a rien sous la main : « NO DATA » (« AUCUNE DONNÉE » en français).</summary>
    public static bool IsNoData(IEnumerable<string> texts) => texts.Any(t => Regex.IsMatch(t ?? "", @"NO\s*DATA|AUCUNE\s*DONN", RegexOptions.IgnoreCase));
    private static readonly Regex CompRe = new(@"C[O0][MN]P(?:OSITION)?\W*([0-9][0-9.,]*)\s*([mk]?)\s*S\s*C\s*U", RegexOptions.IgnoreCase);
    private static readonly Regex MatRe = new(@"([0-9][0-9.,]{0,6})[ \t]*%[ \t]*([A-ZÀ-Ÿ][A-ZÀ-Ÿa-zà-ÿ ()'\-]{1,40}?)[ \t]*([0-9]{1,4})?[ \t]*$", RegexOptions.IgnoreCase | RegexOptions.Multiline);

    /// <summary>Volume (mSCU) par unité de masse, relevé en jeu (Corundum : 422,18 mSCU pour 242, 619,29 pour 355).</summary>
    public const double MilliScuPerMass = 1.7445;

    public static RockReading? Parse(IEnumerable<string> texts, IEnumerable<string>? known = null)
    {
        var names = KnownNames(known);
        var masses = new List<int>();
        var comps = new List<double>();
        var resList = new List<double>();
        var instList = new List<double>();
        var rows = new List<Row>();
        var textCount = 0;
        foreach (var raw in texts)
        {
            textCount++;
            var t = Clean(raw ?? "");
            var m = MassRe.Match(t);
            if (m.Success && int.TryParse(m.Groups[1].Value.Replace('O', '0').Replace('o', '0').Replace('Q', '0'), out var mass) && mass > 0) masses.Add(mass);
            // « RES: +25% 24% » quand le laser modifie la résistance : la valeur du caillou est la dernière de la ligne
            foreach (var line in t.Split('\n'))
            {
                if (ResLineRe.IsMatch(line) && PercentRe.Matches(line).LastOrDefault() is { } rp && Num(rp.Groups[1].Value) is double res && res <= 100) resList.Add(res);
                if (InstLineRe.IsMatch(line) && NumberRe.Matches(line).LastOrDefault() is { } ip && Num(ip.Value) is double inst) instList.Add(inst);
            }
            var c = CompRe.Match(t);
            if (c.Success && Num(c.Groups[1].Value) is double comp && comp > 0)
                comps.Add(c.Groups[2].Value.ToLowerInvariant() switch { "m" => comp / 1000, "k" => comp * 1000, _ => comp });
            foreach (Match mm in MatRe.Matches(t))
            {
                var rawName = Regex.Replace(mm.Groups[2].Value.Trim(), @"\s+", " ").ToUpperInvariant();
                if (rawName.StartsWith("COMP") || rawName.Length < 2) continue;
                var pct = PctToken(mm.Groups[1].Value);
                if (pct < 0 || pct > 100) continue;
                rows.Add(new Row(textCount, pct, Canonical(rawName, names), int.TryParse(mm.Groups[3].Value, out var q) && q <= 1000 ? q : null));
            }
        }
        if (rows.Count == 0) return null;

        // Regroupement des lectures par pourcentage (les chiffres sont bien mieux lus que les noms) :
        // deux lignes du même minerai (deux qualités) restent séparées, les noms ratés rejoignent leur ligne.
        var knownSet = new HashSet<string>(names.Select(n => n.Name)) { "INERT MATERIALS" };
        var groups = new List<List<Row>>();
        foreach (var r in rows)
        {
            var g = groups.FirstOrDefault(x => Math.Abs(x[0].Pct - r.Pct) < 0.005);
            if (g != null) g.Add(r); else groups.Add(new() { r });
        }
        string GroupName(List<Row> g) => g.GroupBy(r => r.Name).OrderByDescending(x => knownSet.Contains(x.Key)).ThenByDescending(x => x.Count()).First().Key;
        int Support(List<Row> g) => g.Select(r => r.Text).Distinct().Count();
        // Un chiffre mal lu (4.80 → 4.88, 95.03 → 95.83) : même minerai, un seul caractère d'écart → même ligne
        for (var changed = true; changed;)
        {
            changed = false;
            foreach (var a in groups.ToList())
            foreach (var b in groups.ToList())
            {
                if (a == b || !groups.Contains(a) || !groups.Contains(b) || GroupName(a) != GroupName(b)) continue;
                if (!OneCharApart(a[0].Pct, b[0].Pct)) continue;
                var (keep, drop) = Support(a) >= Support(b) ? (a, b) : (b, a);
                keep.AddRange(drop.Select(r => r with { Pct = keep[0].Pct }));
                groups.Remove(drop);
                changed = true;
            }
        }
        // Nom resté inconnu et vu une seule fois sur plusieurs lectures : bruit
        if (textCount > 1) groups.RemoveAll(g => !knownSet.Contains(GroupName(g)) && Support(g) < 2 && groups.Count > 1);
        // Total au-dessus de 100 % : une ligne en trop (chiffre perdu, ex. « 3.03 » pour « 95.03 ») — on retire la moins vue
        while (groups.Count > 1 && groups.Sum(g => g[0].Pct) > 100.5)
        {
            var weakest = groups.OrderBy(Support).ThenBy(g => g[0].Pct).First();
            var after = groups.Sum(g => g[0].Pct) - weakest[0].Pct;
            if (Math.Abs(after - 100) >= Math.Abs(groups.Sum(g => g[0].Pct) - 100) || Support(weakest) >= Support(groups.OrderByDescending(Support).First())) break;
            groups.Remove(weakest);
        }

        var materials = groups.Select(g =>
        {
            // Qualité : la plus fréquente, en préférant les valeurs à 3 chiffres (un chiffre perdu donne « 8 » pour « 588 »)
            var qs = g.Select(r => r.Q).Where(q => q is >= 0 and <= 1000).Select(q => q!.Value).ToList();
            var pool = qs.Any(q => q >= 100) ? qs.Where(q => q >= 100).ToList() : qs;
            int? qual = pool.Count > 0 ? pool.GroupBy(q => q).OrderByDescending(x => x.Count()).First().Key : null;
            return new RockMaterial(GroupName(g), g[0].Pct, qual);
        }).ToList();
        materials = FixPercents(materials);

        int? massV = masses.Count > 0 ? masses.GroupBy(x => x).OrderByDescending(g => g.Count()).First().Key : null;
        double? scu = comps.Count > 0 ? comps.GroupBy(x => Math.Round(x, 4)).OrderByDescending(g => g.Count()).First().Key : null;
        // Le volume dépend de la densité de chaque caillou : il n'est pas déduit de la masse
        static double? Vote(List<double> l) => l.Count > 0 ? l.GroupBy(x => Math.Round(x, 2)).OrderByDescending(g => g.Count()).First().Key : null;
        return new RockReading(massV, scu, false, materials, Vote(resList), Vote(instList));
    }

    /// <summary>Minerais connus (clé sans accents ni « (ORE) ») → nom anglais affiché.</summary>
    private static List<(string Key, string Name)> KnownNames(IEnumerable<string>? known)
    {
        var list = new List<(string, string)>();
        foreach (var n in (known ?? Enumerable.Empty<string>()).Concat(PriceBook.French.Values))
        {
            var k = PriceBook.Key(n);
            if (k.Length >= 3 && !list.Any(x => x.Item1 == k)) list.Add((k, k));
        }
        return list;
    }

    /// <summary>Nom lu → minerai connu le plus proche (ou le nom lu tel quel si rien n'est assez proche).</summary>
    internal static string Canonical(string rawName, List<(string Key, string Name)> names)
    {
        if (PriceBook.IsInert(rawName)) return "INERT MATERIALS";
        // « ASLARITECRAW) » : la parenthèse de « (RAW) » est souvent lue « c » ou perdue
        var stripped = Regex.Replace(rawName, @"[\(C]?\s*(RAW|ORE|BRUT|MINERAI)\s*\)?\s*[A-Z]?\s*$", "", RegexOptions.IgnoreCase);
        var key = PriceBook.Key(stripped);
        if (PriceBook.French.TryGetValue(key, out var en)) key = en;
        if (key.Length < 3 || names.Count == 0) return key.Length >= 2 ? key : rawName;
        if (names.Any(n => n.Key == key)) return key;
        var ranked = names.Select(n => (n.Name, D: PriceBook.Distance(n.Key, key))).OrderBy(x => x.D).ToList();
        var best = ranked[0];
        var second = ranked.Count > 1 ? ranked[1].D : int.MaxValue;
        var limit = Math.Max(2, (int)Math.Round(key.Length * 0.4));
        return best.D <= limit && second - best.D >= 2 ? best.Name : key;
    }

    private static double? Num(string s)
    {
        s = s.Trim().TrimEnd('.', ',');
        // 1,234.56 ou 1 234,56 : le dernier séparateur suivi de 1-2 chiffres est la virgule décimale
        var m = Regex.Match(s, @"^(.*?)[.,](\d{1,2})$");
        var text = m.Success ? Regex.Replace(m.Groups[1].Value, "[.,]", "") + "." + m.Groups[2].Value : Regex.Replace(s, "[.,]", "");
        return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;
    }

    private static double PctToken(string s) => Num(s) ?? -1;

    /// <summary>
    /// Les pourcentages font 100 au total. Un zéro barré lu « 8 » donne 180 % : on essaie de remplacer
    /// des 8, 6 ou 9 par des 0 pour retomber sur un total de 100.
    /// </summary>
    private static List<RockMaterial> FixPercents(List<RockMaterial> mats)
    {
        if (mats.Count == 1) return new() { mats[0] with { Percent = 100 } };
        var options = mats.Select(m => Variants(m.Percent)).ToList();
        double bestGap = double.MaxValue; int bestChanges = int.MaxValue; double[]? best = null;
        void Walk(int i, double sum, int changes, double[] pick)
        {
            if (i == options.Count)
            {
                var gap = Math.Abs(sum - 100);
                if (gap < bestGap - 0.01 || (Math.Abs(gap - bestGap) <= 0.01 && changes < bestChanges)) { bestGap = gap; bestChanges = changes; best = (double[])pick.Clone(); }
                return;
            }
            foreach (var (v, ch) in options[i]) { pick[i] = v; Walk(i + 1, sum + v, changes + ch, pick); }
        }
        if (options.Aggregate(1L, (a, o) => a * o.Count) <= 5000) Walk(0, 0, 0, new double[options.Count]);
        if (best == null || bestGap > 2) return mats.Select(m => m with { Percent = Math.Clamp(m.Percent, 0, 100) }).ToList();
        return mats.Select((m, i) => m with { Percent = best[i] }).ToList();
    }

    private static List<(double, int)> Variants(double pct)
    {
        var list = new List<(double, int)>();
        if (pct < 0) { list.Add((0, 3)); return list; }
        var s = pct.ToString("0.00", CultureInfo.InvariantCulture);
        var idx = Enumerable.Range(0, s.Length).Where(i => s[i] is '8' or '6' or '9').ToList();
        for (var mask = 0; mask < 1 << Math.Min(idx.Count, 5); mask++)
        {
            var chars = s.ToCharArray(); var n = 0;
            for (var b = 0; b < Math.Min(idx.Count, 5); b++) if ((mask & 1 << b) != 0) { chars[idx[b]] = '0'; n++; }
            var v = double.Parse(new string(chars), CultureInfo.InvariantCulture);
            if (v <= 100) list.Add((v, n));
        }
        if (list.Count == 0) list.Add((Math.Min(pct, 100), 3));
        return list;
    }
}

/// <summary>Prix de revente du minerai raffiné (meilleur terminal), d'après les données du site (UEX).</summary>
public sealed class PriceBook
{
    public sealed record Commodity(int Id, string Name, string? Code, bool IsRaw, int? Parent, string? Image);
    public sealed record Best(double Price, string Terminal, string? System);

    private readonly List<Commodity> _commodities;
    private readonly Dictionary<int, Best> _best;
    public DateTime LoadedAt { get; } = DateTime.UtcNow;

    private PriceBook(List<Commodity> c, Dictionary<int, Best> b) { _commodities = c; _best = b; }

    public static async Task<PriceBook> LoadAsync()
    {
        using var comDoc = await SiteApi.GetAsync("sc_commodities?select=id,name,code,is_raw,id_parent,image_url,custom_image_url&limit=2000");
        // Meilleur prix par ressource, calculé par le site (une ligne par ressource)
        using var priceDoc = await SiteApi.RpcAsync("best_sell_prices", new { });
        var com = comDoc.RootElement; var prices = priceDoc.RootElement;
        var commodities = new List<Commodity>();
        foreach (var e in com.EnumerateArray())
            commodities.Add(new Commodity(e.GetProperty("id").GetInt32(), e.GetProperty("name").GetString() ?? "",
                e.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String ? code.GetString() : null,
                e.TryGetProperty("is_raw", out var r) && r.ValueKind == JsonValueKind.True,
                e.TryGetProperty("id_parent", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : null,
                Str(e, "custom_image_url") ?? Str(e, "image_url")));
        var best = new Dictionary<int, Best>();
        foreach (var e in prices.EnumerateArray())
        {
            if (e.GetProperty("id_commodity").ValueKind != JsonValueKind.Number) continue;
            best[e.GetProperty("id_commodity").GetInt32()] = new Best(e.GetProperty("price").GetDouble(),
                Str(e, "terminal") ?? "Terminal", Str(e, "star_system"));
        }
        return new PriceBook(commodities, best);
    }

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetString()) ? v.GetString() : null;

    /// <summary>Image d'une ressource : version brute de préférence, comme la page Tournée de minage du site.</summary>
    public string? ImageFor(string name)
    {
        var key = Key(name);
        if (French.TryGetValue(key, out var en)) key = en;
        if (key.Length < 3) return null;
        var same = _commodities.Where(c => Key(c.Name) == key).OrderByDescending(c => c.IsRaw || Regex.IsMatch(c.Name, @"\((raw|ore)\)", RegexOptions.IgnoreCase)).ToList();
        return same.Select(c => c.Image).FirstOrDefault(i => i != null);
    }

    /// <summary>Télécharge à l'avance les images des minerais (une dizaine d'images différentes).</summary>
    public void Preload()
    {
        foreach (var url in _commodities.Where(c => c.IsRaw).Select(c => c.Image).Where(u => u != null).Distinct())
            _ = ImageCache.GetAsync(url!);
    }

    internal static string Key(string s)
    {
        var plain = new string(s.Normalize(System.Text.NormalizationForm.FormD)
            .Where(ch => CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark).ToArray());
        return Regex.Replace(Regex.Replace(plain.ToUpperInvariant(), @"\((RAW|ORE|BRUT|M|B)\)", ""), "[^A-Z]", "");
    }

    /// <summary>Noms du jeu en français → nom anglais des données UEX.</summary>
    internal static readonly Dictionary<string, string> French = new()
    {
        ["OR"] = "GOLD", ["CUIVRE"] = "COPPER", ["FER"] = "IRON", ["TITANE"] = "TITANIUM", ["TUNGSTENE"] = "TUNGSTEN",
        ["ETAIN"] = "TIN", ["DIAMANT"] = "DIAMOND", ["CORINDON"] = "CORUNDUM", ["GLACE"] = "ICE", ["SILICIUM"] = "SILICON",
        ["ALUMINIUM"] = "ALUMINUM", ["BERYL"] = "BERYL", ["QUARTZ"] = "QUARTZ"
    };

    /// <summary>Matériaux inertes (« INERT MATERIALS », « MATÉRIAUX INERTES », souvent coupé à l'écran).</summary>
    public static bool IsInert(string name)
    {
        var k = Key(name);
        return k.Contains("INERT") || k.EndsWith("TES") && k.Length <= 6 && !k.StartsWith("BEXA");
    }

    /// <summary>Minerai raffiné correspondant au nom lu (« CORUNDUM (RAW) » → Corundum).</summary>
    public Commodity? Refined(string ocrName)
    {
        if (IsInert(ocrName)) return null;
        var key = Key(ocrName);
        if (French.TryGetValue(key, out var en)) key = en;
        if (key.Length < 2) return null;
        var refined = _commodities.Where(c => !c.IsRaw && !Regex.IsMatch(c.Name, @"\((raw|ore)\)", RegexOptions.IgnoreCase)).ToList();
        var exact = refined.FirstOrDefault(c => Key(c.Name) == key);
        if (exact != null) return exact;
        // Lecture imparfaite : nom le plus proche (au plus 2 lettres d'écart)
        if (key.Length < 4) return null;   // nom trop court pour deviner sans risque
        var near = refined.Select(c => (c, d: Distance(Key(c.Name), key))).Where(x => x.d <= Math.Max(1, key.Length / 5)).OrderBy(x => x.d).FirstOrDefault();
        return near.c;
    }

    public Best? BestPrice(Commodity c) => _best.TryGetValue(c.Id, out var b) ? b : null;

    internal static int Distance(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
        for (var j = 1; j <= b.Length; j++)
            d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }
}

/// <summary>Valeur du caillou une fois raffiné, ligne par ligne.</summary>
public sealed record RockLine(string Name, int? Quality, double Scu, double? Value, string? Where, string? Image = null);
public sealed record RockValuation(RockReading Reading, List<RockLine> Lines, double Total, string Method, double YieldPct);

public static class RockValuer
{
    /// <summary>Rendement de base selon la méthode, comme le calculateur du site (UEX ne donne pas de %).</summary>
    public static readonly (string Name, double Yield)[] Methods =
    {
        ("Dinyx Solventation", 90), ("Ferron Exchange", 90), ("Pyrometric Chromalysis", 90),
        ("Electrostarolysis", 75), ("Gaskin Process", 75), ("Thermonatic Deposition", 75),
        ("Cormack", 60), ("Kazen Winnowing", 60), ("XCR Reaction", 60)
    };

    public static double YieldOf(string method) => Methods.FirstOrDefault(m => m.Name == method).Yield is var y and > 0 ? y : 90;

    public static RockValuation Value(RockReading r, PriceBook prices, string method)
    {
        var yield = YieldOf(method);
        var lines = new List<RockLine>();
        double total = 0;
        foreach (var m in r.Materials.OrderByDescending(x => x.Percent))
        {
            var scu = (r.Scu ?? 0) * m.Percent / 100;
            var refined = prices.Refined(m.Name);
            var best = refined != null ? prices.BestPrice(refined) : null;
            double? value = best != null ? scu * yield / 100 * best.Price : null;
            if (value is double v) total += v;
            var name = refined?.Name ?? (PriceBook.IsInert(m.Name) ? "Matériaux inertes" : CultureInfo.GetCultureInfo("fr-FR").TextInfo.ToTitleCase(m.Name.ToLowerInvariant()));
            lines.Add(new RockLine(name, m.Quality, scu, value,
                best != null ? $"{best.Terminal}{(best.System != null ? " · " + best.System : "")} · {best.Price.ToString("N0", CultureInfo.GetCultureInfo("fr-FR"))}/SCU" : null,
                prices.ImageFor(refined?.Name ?? m.Name)));
        }
        return new RockValuation(r, lines, total, method, yield);
    }
}
