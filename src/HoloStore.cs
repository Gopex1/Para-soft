using System.Security.Cryptography;
using System.Text;
using ParallaxSignature.GameData;

namespace ParallaxSignature;

/// <summary>
/// Hologrammes des vaisseaux et du personnage, fabriqués par le programme à partir des fichiers du jeu installés sur ce PC
/// (accord de CIG : les modèles restent dans le programme, rien n'est diffusé ni vendu). Lecture seule du dossier du jeu ;
/// les images restent en mémoire et ne sont servies qu'à la fenêtre du programme.
/// </summary>
public static class HoloStore
{
    private static GameModels? _gm;
    private static string? _p4k;
    private static Task? _loading;
    private static readonly Dictionary<string, IReadOnlyDictionary<string, string>> _kits = new();

    public static bool Ready => _gm != null;
    public static bool HasBody => _gm != null;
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

    /// <summary>Clé courte d'un équipement (pour l'adresse de l'image), retenue pour pouvoir le redessiner.</summary>
    public static string KitKey(IReadOnlyDictionary<string, string> kit)
    {
        var armor = kit.Where(k => k.Key.StartsWith("Armor_", StringComparison.OrdinalIgnoreCase))
            .OrderBy(k => k.Key, StringComparer.OrdinalIgnoreCase).ToList();
        if (armor.Count == 0) return "nu";
        var key = Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(string.Join("|", armor.Select(k => k.Key + "=" + k.Value)))))[..12].ToLowerInvariant();
        lock (_kits) _kits[key] = armor.ToDictionary(k => k.Key, k => k.Value);
        return key;
    }

    /// <summary>Image demandée par l'interface : « vaisseau_34 », « vaisseau_top », « char_clé_base », « char_clé_head »…</summary>
    public static byte[]? Get(string name)
    {
        var gm = _gm;
        if (gm == null) return null;
        var n = Path.GetFileNameWithoutExtension(name);
        try
        {
            if (n.StartsWith("char_", StringComparison.OrdinalIgnoreCase))
            {
                var parts = n.Split('_', 3);
                if (parts.Length < 3) return null;
                IReadOnlyDictionary<string, string> kit = new Dictionary<string, string>();
                if (parts[1] != "nu") lock (_kits) { if (!_kits.TryGetValue(parts[1], out var k)) return null; kit = k; }
                var c = gm.Character(kit);
                if (c == null) return null;
                return parts[2] == "base" ? c.Value.Base : c.Value.Zones.TryGetValue(parts[2], out var z) && z.Length > 0 ? z : null;
            }
            var i = n.LastIndexOf('_');
            if (i <= 0) return null;
            return gm.Ship(n[..i], n[(i + 1)..]);
        }
        catch (Exception ex) { Diagnostic.Log("Hologramme " + name + " : " + ex.Message); return null; }
    }
}
