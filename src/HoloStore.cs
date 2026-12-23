using ParallaxSignature.GameData;

namespace ParallaxSignature;

/// <summary>
/// Hologrammes des vaisseaux, fabriqués par le programme à partir des fichiers du jeu installés sur ce PC
/// : les modèles restent dans le programme, rien n'est diffusé ni vendu. Lecture seule du dossier du jeu ;
/// les images restent en mémoire et ne sont servies qu'à la fenêtre du programme.
/// </summary>
public static class HoloStore
{
    private static GameModels? _gm;
    private static string? _p4k;
    private static Task? _loading;

    public static bool Ready => _gm != null;
    public static GameModels? Models => _gm;

    /// <summary>Prépare la lecture des fichiers du jeu (en arrière-plan) à partir du chemin du Game.log.</summary>
    public static void Init(string? gameLogPath)
    {
        if (string.IsNullOrEmpty(gameLogPath)) return;
        var dir = Path.GetDirectoryName(gameLogPath);
        if (dir == null) return;
        var p4k = Path.Combine(dir, "Data.p4k");
        if (!File.Exists(p4k) || p4k.Equals(_p4k, StringComparison.OrdinalIgnoreCase) || _loading is { IsCompleted: false }) return;
        _p4k = p4k;
        _loading = Task.Run(() =>
        {
            try
            {
                var cache = Path.Combine(Settings.Folder, "p4k-index.bin");
                var gm = new GameModels(p4k, cache);
                var old = _gm; _gm = gm; old?.Dispose();
                Diagnostic.Log($"Hologrammes : {gm.ShipIds.Count} vaisseaux lus dans {p4k}");
            }
            catch (Exception ex) { Diagnostic.Log("Hologrammes : fichiers du jeu illisibles : " + ex.Message); _p4k = null; }
        });
    }

    /// <summary>Identifiant d'hologramme pour un vaisseau (classe du jeu ou nom affiché), ou null.</summary>
    public static string? IdFor(string? shipClass, string? shipName = null) => _gm?.ShipId(shipClass, shipName);

    /// <summary>Image demandée par l'interface : « vaisseau_34 » ou « vaisseau_top ».</summary>
    public static byte[]? Get(string name)
    {
        var gm = _gm;
        if (gm == null) return null;
        var n = Path.GetFileNameWithoutExtension(name);
        try
        {
            var i = n.LastIndexOf('_');
            if (i <= 0) return null;
            var view = n[(i + 1)..];
            if (view is not ("top" or "34") && !System.Text.RegularExpressions.Regex.IsMatch(view, @"^r\d{3}$")) return null;
            // Le site (page Corpo en direct ouverte dans le programme) demande par le nom de classe du jeu (« AEGS_Gladius »)
            return gm.Ship(n[..i], view) ?? (gm.ShipId(Uri.UnescapeDataString(n[..i]), null) is string id ? gm.Ship(id, view) : null);
        }
        catch (Exception ex) { Diagnostic.Log("Hologramme " + name + " : " + ex.Message); return null; }
    }

    /// <summary>
    /// Outil de la direction : cherche les polices dans les fichiers du jeu de ce PC et les copie dans le dossier
    /// du programme (…\ParallaxSignature\polices-jeu). Rien n'est envoyé ailleurs.
    /// </summary>
    public static string ExtractFonts(string? gameLogPath)
    {
        var dir = string.IsNullOrEmpty(gameLogPath) ? null : Path.GetDirectoryName(gameLogPath);
        var p4kPath = dir == null ? null : Path.Combine(dir, "Data.p4k");
        if (p4kPath == null || !File.Exists(p4kPath)) return "Fichiers du jeu introuvables.";
        string[] ext = { ".ttf", ".otf", ".ttc", ".woff", ".woff2", ".fnt", ".gfx", ".swf" };
        bool Font(string p) => p.Contains("font", StringComparison.OrdinalIgnoreCase)
            || ext.Any(e => p.EndsWith(e, StringComparison.OrdinalIgnoreCase) && e is ".ttf" or ".otf" or ".ttc" or ".woff" or ".woff2");
        using var pk = new P4k(p4kPath, Font);
        var outDir = Path.Combine(Settings.Folder, "polices-jeu");
        Directory.CreateDirectory(outDir);
        var list = new System.Text.StringBuilder();
        int copied = 0; long total = 0;
        foreach (var e in pk.Entries.Values.OrderBy(x => x.Path))
        {
            list.AppendLine($"{e.Size,12}  {e.Path}");
            var pl = e.Path.ToLowerInvariant();
            var isFont = ext.Take(5).Any(x => pl.EndsWith(x))
                || pl.EndsWith("fontconfig.xml") && !pl.Contains(@"\localization\")
                || pl.StartsWith(@"data\ui\fonts\") || pl.StartsWith(@"engine\fonts\") && pl.EndsWith(".xml")
                || pl.Contains(@"\english\hud_font") || pl.Contains(@"\french\hud_font");
            if (!isFont || e.Size > 30_000_000 || total + e.Size > 300_000_000) continue;
            try
            {
                var b = pk.Read(e.Path);
                if (b == null) { list.AppendLine("   ! illisible : " + pk.Why(e.Path)); continue; }
                File.WriteAllBytes(Path.Combine(outDir, e.Path.Replace('\\', '_').Replace('/', '_')), b);
                copied++; total += b.Length;
                list.AppendLine("   copié");
            }
            catch (Exception ex) { list.AppendLine("   ! " + ex.Message); }
        }
        File.WriteAllText(Path.Combine(outDir, "liste.txt"), list.ToString());
        return $"{pk.Entries.Count} fichiers trouvés, {copied} polices copiées dans {outDir}";
    }
}
