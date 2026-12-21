using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ParallaxSignature;

/// <summary>
/// Hologrammes des vaisseaux et du personnage, tirés des modèles 3D des fichiers du jeu.
/// CIG autorise leur usage à condition qu'ils restent strictement dans le programme (pas de diffusion, pas de vente) : les images sont donc
/// livrées chiffrées (holo.pak), la clé n'est ni dans le dépôt ni dans le programme. Elle est donnée par le site
/// aux seuls membres connectés, et les images ne sont déchiffrées qu'en mémoire (jamais écrites sur le disque).
/// </summary>
public static class HoloStore
{
    private static Dictionary<string, byte[]>? _files;
    private static bool _loading;

    public static bool Ready => _files != null;

    /// <summary>Synonymes : classes du jeu qui partagent la coque d'un autre modèle.</summary>
    private static readonly Dictionary<string, string> Alias = new(StringComparer.OrdinalIgnoreCase)
    {
        ["drak_cutlass"] = "drak_cutlass_black", ["drak_cutlass_steel"] = "drak_cutlass_black", ["drak_cutlass_tactical"] = "drak_cutlass_black",
        ["xian_khartu"] = "xian_scout", ["crus_mercury"] = "crus_star_runner", ["krig_merlin"] = "krig_p52_merlin",
        ["rsi_ursa"] = "rsi_ursa_rover", ["argo_mpuv_cargo"] = "argo_mpuv", ["argo_mpuv_passenger"] = "argo_mpuv_transport"
    };

    private static string Norm(string s) => Regex.Replace(s.Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_'), "_+", "_");

    /// <summary>Identifiant d'hologramme pour un vaisseau (classe du jeu, ou nom affiché), ou null si on n'a pas son modèle.</summary>
    public static string? IdFor(string? shipClass, string? shipName = null)
    {
        if (_ids == null) return null;
        if (!string.IsNullOrWhiteSpace(shipClass))
        {
            var c = Norm(shipClass);
            // La plus longue correspondance : « misc_freelancer_max » avant « misc_freelancer »
            string? best = null;
            foreach (var id in _ids)
                if ((c == id || c.StartsWith(id + "_")) && (best == null || id.Length > best.Length)) best = id;
            foreach (var (k, v) in Alias)
                if ((c == k || c.StartsWith(k + "_")) && _ids.Contains(v) && (best == null || k.Length > best.Length)) best = v;
            if (best != null) return best;
        }
        if (!string.IsNullOrWhiteSpace(shipName))
        {
            var n = Norm(shipName);
            string? best = null;
            foreach (var id in _ids)
            {
                var bare = id.Contains('_') ? id[(id.IndexOf('_') + 1)..] : id;
                if ((n == bare || n.StartsWith(bare + "_")) && (best == null || bare.Length > best.Length)) best = id;
            }
            return best;
        }
        return null;
    }

    private static HashSet<string>? _ids;

    /// <summary>L'hologramme du personnage (corps et zones de blessure) est disponible.</summary>
    public static bool HasBody => _files != null && _files.ContainsKey("body_base.webp");

    /// <summary>Récupère la clé auprès du site (membres connectés) et déchiffre les images en mémoire.</summary>
    public static async Task EnsureAsync()
    {
        if (_files != null || _loading || !AuthService.SignedIn) return;
        _loading = true;
        try
        {
            using var doc = await SiteApi.RpcAsync("holo_key", new { });
            var b64 = doc.RootElement.ValueKind == JsonValueKind.String ? doc.RootElement.GetString() : null;
            if (string.IsNullOrEmpty(b64)) return;
            using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("holo.pak");
            if (s == null) return;
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            var all = ms.ToArray();
            _files = Parse(Decrypt(all, Convert.FromBase64String(b64)));
            _ids = new HashSet<string>(_files.Keys.Where(k => k.EndsWith("_34.webp")).Select(k => k[..^8]), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) { Diagnostic.Log("Hologrammes : " + ex.Message); }
        finally { _loading = false; }
    }

    private static byte[] Decrypt(byte[] all, byte[] key)
    {
        var nonce = all.AsSpan(0, 12);
        var tag = all.AsSpan(all.Length - 16, 16);
        var cipher = all.AsSpan(12, all.Length - 28);
        var plain = new byte[cipher.Length];
        using (var gcm = new AesGcm(key, 16)) gcm.Decrypt(nonce, cipher, tag, plain, Encoding.ASCII.GetBytes("parallax-holo-v1"));
        Array.Clear(key);
        return plain;
    }

    private static Dictionary<string, byte[]> Parse(byte[] b)
    {
        var d = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        if (b.Length < 8 || Encoding.ASCII.GetString(b, 0, 4) != "HOLO") return d;
        var n = BitConverter.ToInt32(b, 4);
        var p = 8;
        for (var i = 0; i < n && p < b.Length; i++)
        {
            int nl = BitConverter.ToUInt16(b, p); p += 2;
            var name = Encoding.UTF8.GetString(b, p, nl); p += nl;
            var len = BitConverter.ToInt32(b, p); p += 4;
            d[name] = b.AsSpan(p, len).ToArray(); p += len;
        }
        return d;
    }

    /// <summary>Image déchiffrée (par ex. « cutlass_34.webp »), seulement pour l'interface du programme.</summary>
    public static byte[]? Get(string name) => _files != null && _files.TryGetValue(name, out var v) ? v : null;
}
