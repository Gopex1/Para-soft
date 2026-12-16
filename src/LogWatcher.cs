using System.Text;
using System.Text.RegularExpressions;

namespace ParallaxSignature;

/// <summary>
/// Lit en continu le fichier Game.log écrit par le jeu (lecture seule, sans le bloquer).
/// Pour l'instant : alerte quand des ordres de raffinage sont terminés.
/// </summary>
public sealed partial class LogWatcher : IDisposable
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    private string? _path;
    private long _position = -1;
    private string _partial = "";

    public event Action<string>? RefineryCompleted;

    public static readonly string[] DefaultPaths =
    {
        @"C:\Program Files\Roberts Space Industries\StarCitizen\LIVE\Game.log",
        @"D:\Roberts Space Industries\StarCitizen\LIVE\Game.log",
        @"D:\Program Files\Roberts Space Industries\StarCitizen\LIVE\Game.log",
        @"E:\Roberts Space Industries\StarCitizen\LIVE\Game.log",
        @"C:\Roberts Space Industries\StarCitizen\LIVE\Game.log"
    };

    public static string? FindGameLog(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured)) return configured;
        return DefaultPaths.FirstOrDefault(File.Exists);
    }

    public LogWatcher() => _timer.Tick += (_, _) => Poll();

    public void Start(string? path)
    {
        _path = path;
        _position = -1;   // on démarre à la fin du fichier : seules les nouvelles lignes comptent
        _partial = "";
        _timer.Enabled = path != null;
    }

    public void Stop() => _timer.Enabled = false;

    private void Poll()
    {
        if (_path == null || !File.Exists(_path)) return;
        try
        {
            using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (_position < 0 || fs.Length < _position)
            {
                // premier passage, ou nouveau fichier (le jeu le recrée à chaque lancement)
                _position = _position < 0 ? fs.Length : 0;
                _partial = "";
                if (_position == fs.Length) return;
            }
            if (fs.Length == _position) return;
            fs.Seek(_position, SeekOrigin.Begin);
            var buffer = new byte[Math.Min(fs.Length - _position, 4 * 1024 * 1024)];
            var read = fs.Read(buffer, 0, buffer.Length);
            _position += read;
            var text = _partial + Encoding.UTF8.GetString(buffer, 0, read);
            var lines = text.Split('\n');
            _partial = lines[^1];
            foreach (var line in lines.Take(lines.Length - 1)) Handle(line);
        }
        catch (IOException) { /* fichier momentanément indisponible */ }
        catch (UnauthorizedAccessException) { /* idem */ }
    }

    [GeneratedRegex("Added notification \"(?<msg>[^\"]*Refinery Work Order[^\"]*)\"", RegexOptions.IgnoreCase)]
    private static partial Regex RefineryLine();

    private void Handle(string line)
    {
        if (!line.Contains("SHUDEvent_OnNotification", StringComparison.Ordinal)) return;
        var m = RefineryLine().Match(line);
        if (!m.Success) return;
        var msg = m.Groups["msg"].Value.Trim().TrimEnd(':').Trim();
        RefineryCompleted?.Invoke(msg);
    }

    public void Dispose() => _timer.Dispose();
}
