using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ParallaxSignature;

/// <summary>
/// Hologrammes des vaisseaux, tirés des modèles 3D du Fankit officiel de CIG.
/// CIG autorise leur usage à condition qu'ils restent strictement dans le programme : les images sont donc
/// livrées chiffrées (holo.pak), la clé n'est ni dans le dépôt ni dans le programme. Elle est donnée par le site
/// aux seuls membres connectés, et les images ne sont déchiffrées qu'en mémoire (jamais écrites sur le disque).
/// </summary>
public static class HoloStore
{
    private static Dictionary<string, byte[]>? _files;
    private static bool _loading;

    public static bool Ready => _files != null;

    /// <summary>Vaisseaux du Fankit : identifiant de l'image et motifs reconnus (classe du jeu ou nom affiché).</summary>
    private static readonly (string Id, Regex Match)[] Ships =
    {
        ("sabre", new(@"^aegs[_ ]sabre(?![_ ](raven|peregrine))|^sabre(?! (raven|peregrine))", RegexOptions.IgnoreCase)),
        ("f7cm", new(@"^anvl[_ ]hornet[_ ]f7c[_ ]?m|^f7c-?m\b", RegexOptions.IgnoreCase)),
        ("khartu", new(@"^xian[_ ]scout|khartu", RegexOptions.IgnoreCase)),
        ("mpuv", new(@"^argo[_ ]mpuv(?![_ ](passenger|transport|tractor))|^mpuv(?! (passenger|transport|tractor|personnel))", RegexOptions.IgnoreCase)),
        ("defender", new(@"^banu[_ ]defender|^defender\b", RegexOptions.IgnoreCase)),
        ("mustang", new(@"^cnou[_ ]mustang|^mustang\b", RegexOptions.IgnoreCase)),
        ("mercury", new(@"^crus[_ ]star[_ ]?runner|mercury", RegexOptions.IgnoreCase)),
        ("cutlass", new(@"^drak[_ ]cutlass[_ ](black|blue|red)|^cutlass (black|blue|red)", RegexOptions.IgnoreCase)),
        ("blade", new(@"^vncl[_ ]blade|^(esperia )?blade$", RegexOptions.IgnoreCase)),
        ("merlin", new(@"^krig[_ ]p52|merlin", RegexOptions.IgnoreCase)),
        ("freelancer", new(@"^misc[_ ]freelancer|^freelancer", RegexOptions.IgnoreCase)),
        ("600i", new(@"^orig[_ ]600i|^600i", RegexOptions.IgnoreCase)),
        ("constellation", new(@"^rsi[_ ]constellation|^constellation", RegexOptions.IgnoreCase)),
        ("cyclone", new(@"^tmbl[_ ]cyclone|^cyclone", RegexOptions.IgnoreCase)),
    };

    /// <summary>Identifiant d'hologramme pour un vaisseau (classe du jeu ou nom), ou null s'il n'est pas dans le Fankit.</summary>
    public static string? IdFor(string? shipClass, string? shipName = null)
    {
        foreach (var s in new[] { shipClass, shipName })
        {
            if (string.IsNullOrWhiteSpace(s)) continue;
            var t = s.Trim();
            foreach (var (id, re) in Ships) if (re.IsMatch(t)) return id;
        }
        return null;
    }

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
