using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace ParallaxSignature;

public sealed record UpdateInfo(Version Version, string Tag, string Notes, string DownloadUrl, long Size, string? Sha256);

/// <summary>
/// Mises à jour depuis la page « Releases » du dépôt GitHub du programme.
/// Le nouveau programme est téléchargé, vérifié (taille et empreinte), puis
/// remplace l'actuel : Windows permet de renommer un programme en cours
/// d'exécution, on renomme donc l'ancien, on met le nouveau à sa place et on relance.
/// </summary>
public static class Updater
{
    private const string ReleasesApi = "https://api.github.com/repos/Gopex1/Para-soft/releases?per_page=15";
    public const string ReleasesPage = "https://github.com/Gopex1/Para-soft/releases";
    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ParallaxSignature");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    private static Version Normalize(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));
    public static Version Current => Normalize(typeof(Updater).Assembly.GetName().Version ?? new Version(0, 0, 0));

    /// <summary>Renvoie la version plus récente disponible, ou null si le programme est à jour.</summary>
    public static async Task<UpdateInfo?> CheckAsync()
    {
        var json = await Http.GetStringAsync(ReleasesApi);
        using var doc = JsonDocument.Parse(json);
        UpdateInfo? best = null;
        foreach (var r in doc.RootElement.EnumerateArray())
        {
            if (r.TryGetProperty("draft", out var draft) && draft.GetBoolean()) continue;
            var tag = r.GetProperty("tag_name").GetString() ?? "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var version)) continue;
            version = Normalize(version);
            foreach (var a in r.GetProperty("assets").EnumerateArray())
            {
                var name = a.GetProperty("name").GetString() ?? "";
                if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                string? sha = null;
                if (a.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String && d.GetString() is { } digest
                    && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                    sha = digest[7..];
                var notes = r.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() ?? "" : "";
                var info = new UpdateInfo(version, tag, notes, a.GetProperty("browser_download_url").GetString() ?? "", a.GetProperty("size").GetInt64(), sha);
                if (best == null || info.Version > best.Version) best = info;
                break;
            }
        }
        return best != null && best.Version > Current && best.DownloadUrl.StartsWith("https://") ? best : null;
    }

    /// <summary>Télécharge et vérifie le nouveau programme ; renvoie son chemin.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo u, IProgress<double> progress)
    {
        var dir = Path.Combine(Settings.Folder, "update");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir, "*.exe")) { try { File.Delete(old); } catch { /* ancien fichier verrouillé */ } }
        var path = Path.Combine(dir, $"ParallaxSignature-{u.Version}.exe");

        using (var res = await Http.GetAsync(u.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
        {
            res.EnsureSuccessStatusCode();
            var total = res.Content.Headers.ContentLength ?? u.Size;
            await using var src = await res.Content.ReadAsStreamAsync();
            await using var dst = File.Create(path);
            var buffer = new byte[128 * 1024];
            long done = 0;
            int n;
            var lastReport = 0.0;
            while ((n = await src.ReadAsync(buffer)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, n));
                done += n;
                var p = total > 0 ? done / (double)total : 0;
                if (p - lastReport >= 0.02 || p >= 1) { progress.Report(p); lastReport = p; }
            }
        }

        var size = new FileInfo(path).Length;
        if (u.Size > 0 && size != u.Size)
        {
            File.Delete(path);
            throw new InvalidOperationException("Le téléchargement est incomplet. Réessayez.");
        }
        if (u.Sha256 != null)
        {
            await using var fs = File.OpenRead(path);
            var hash = Convert.ToHexString(await SHA256.HashDataAsync(fs));
            if (!hash.Equals(u.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                fs.Close();
                File.Delete(path);
                throw new InvalidOperationException("Le fichier téléchargé ne correspond pas à la version publiée. Réessayez.");
            }
        }
        return path;
    }

    /// <summary>Met le nouveau programme à la place de l'actuel et le lance.</summary>
    public static void ApplyAndRestart(string newExe)
    {
        var current = Environment.ProcessPath ?? throw new InvalidOperationException("Emplacement du programme inconnu.");
        var old = current + ".old";
        try { if (File.Exists(old)) File.Delete(old); } catch { /* sera retenté au prochain lancement */ }
        File.Move(current, old);
        try
        {
            File.Move(newExe, current);
        }
        catch
        {
            File.Move(old, current); // on remet l'ancien en place
            throw;
        }
        Process.Start(new ProcessStartInfo(current, "--after-update") { UseShellExecute = true });
    }

    /// <summary>Au lancement : supprime l'ancienne version laissée par une mise à jour.</summary>
    public static void CleanupOld()
    {
        try
        {
            var old = (Environment.ProcessPath ?? "") + ".old";
            if (File.Exists(old)) File.Delete(old);
        }
        catch { /* encore verrouillée : prochain lancement */ }
    }
}

/// <summary>Raccourcis Windows (menu Démarrer, bureau) vers le programme.</summary>
public static class Shortcuts
{
    public static string StartMenuPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Parallax Signature.lnk");
    public static string DesktopPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Parallax Signature.lnk");

    /// <summary>Crée ou met à jour le raccourci (le programme peut avoir été déplacé).</summary>
    public static bool Create(string path)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (exe == null) return false;
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type == null) return false;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic link = shell.CreateShortcut(path);
            link.TargetPath = exe;
            link.WorkingDirectory = Path.GetDirectoryName(exe);
            link.IconLocation = exe + ",0";
            link.Description = "Parallax Signature : identifie le minerai à partir de la signature du scanner";
            link.Save();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
