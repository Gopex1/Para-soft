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
            return gm.Ship(n[..i], n[(i + 1)..]);
        }
        catch (Exception ex) { Diagnostic.Log("Hologramme " + name + " : " + ex.Message); return null; }
    }
}
