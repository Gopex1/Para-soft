using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ParallaxSignature;

/// <summary>
/// Lecture d'une session de jeu (Game.log), avec exactement les mêmes règles que l'import du site
/// (assets/js/game-log.js). Une session = un fichier, identifiée par l'heure de sa première ligne :
/// le site et le programme écrivent la même ligne de profile_game_sessions, sans jamais compter deux fois.
/// </summary>
public sealed partial class SessionParser
{
    [GeneratedRegex(@"Added notification ""(.*)"" \[\d+\] to queue")] private static partial Regex NotifRe();
    [GeneratedRegex(@"^(received blueprints?|nouveaux? (?:sch[ée]mas?|plans?(?: de fabrication)?)|@crafting_hud_notification_received_blueprint|(?:blueprints?|sch[ée]mas?|plans?)(?: de (?:fabrication|craft))? (?:re[çc]u|obtenu|d[ée]bloqu[ée])e?s?)$", RegexOptions.IgnoreCase)] private static partial Regex BpLabel();
    [GeneratedRegex(@"^<(\d{4}-\d\d-\d\dT[\d:.]+Z)>")] private static partial Regex TimeRe();
    [GeneratedRegex(@"Handle\[([^\]\s]+)\]")] private static partial Regex Handle1();
    [GeneratedRegex(@"AccountLoginCharacterStatus_Character.*?\bname ([^\s-][^\s]*)")] private static partial Regex Handle2();
    [GeneratedRegex(@"^(.*?)"" \[\d+\] to queue", RegexOptions.Singleline)] private static partial Regex PendingRe();
    [GeneratedRegex(@"^\[(\d{6,})\]")] private static partial Regex PlayerIdRe();
    [GeneratedRegex(@"Local client node \[(\d+)\] releasing control token for '([A-Za-z0-9_]+?)_\d+'")] private static partial Regex ControlRe();
    [GeneratedRegex(@"Tutorial|_AI_|PU_AI", RegexOptions.IgnoreCase)] private static partial Regex AiRe();
    [GeneratedRegex(@"Player\[([^\]]+)\] Attachment\[uba_prison_undersuit_01\w*?_(\d+),")] private static partial Regex PrisonRe();
    [GeneratedRegex(@"Player\[([^\]]+)\].*CompletionType\[(\w+)\]")] private static partial Regex MissionRe();
    [GeneratedRegex(@"owner player \[(\d+)\].*reason \[(\w+)\] level \[\d+\] -> \[2\].*killer '([^']+)'")] private static partial Regex DestroyedRe();
    [GeneratedRegex(@"CActor::Kill: '([^']+)'.*killed by '([^']+)'")] private static partial Regex DeathRe();
    [GeneratedRegex(@"^(crime committed|crime commis)", RegexOptions.IgnoreCase)] private static partial Regex CrimeRe();
    [GeneratedRegex(@"^crime ?stat", RegexOptions.IgnoreCase)] private static partial Regex CrimeStatRe();
    [GeneratedRegex(@"\s+By\b.*$")] private static partial Regex ByRe();
    [GeneratedRegex(@"[\s:]+$")] private static partial Regex TrailRe();
    [GeneratedRegex(@"[\"":\s]+$")] private static partial Regex PendingTrailRe();

    private readonly Dictionary<string, int> _stats = new()
    {
        ["contracts_ok"] = 0, ["contracts_fail"] = 0, ["ships_destroyed"] = 0, ["crimes"] = 0, ["crimestat"] = 0, ["quantum"] = 0,
        ["blueprints"] = 0, ["kills"] = 0, ["deaths"] = 0, ["prison"] = 0, ["crashes"] = 0, ["ships_lost"] = 0
    };
    private readonly HashSet<string> _handles = new();
    private readonly HashSet<string> _prisonIds = new();
    private readonly Dictionary<string, int> _flown = new();
    private readonly List<string> _lostOwners = new();
    private string? _handle, _playerId, _start, _lastTime, _version, _pendingStart;
    private long _lastQuantum;

    public string? Start => _start;
    public string? LastTime => _lastTime;

    private void Notification(string textIn)
    {
        var i = textIn.IndexOf(':');
        var label = i < 0 ? textIn.Trim() : textIn[..i].Trim();
        if (CrimeRe().IsMatch(label)) _stats["crimes"]++;
        else if (CrimeStatRe().IsMatch(label)) _stats["crimestat"]++;
        if (BpLabel().IsMatch(label)) _stats["blueprints"]++;
    }

    public void Line(string text)
    {
        var t = TimeRe().Match(text);
        if (t.Success && _start == null) _start = t.Groups[1].Value;
        if (_pendingStart != null)
        {
            var joined = _pendingStart + "\n" + TimeRe().Replace(text, "").Trim();
            var pm = PendingRe().Match(joined);
            Notification((pm.Success ? pm.Groups[1].Value : _pendingStart).Replace("\n", " "));
            _pendingStart = null;
        }
        if (t.Success) _lastTime = t.Groups[1].Value;
        if (_version == null && text.Contains("FileVersion:")) _version = text.Split("FileVersion:")[1].Trim();
        if (text.Contains("Handle[") || text.Contains("AccountLoginCharacterStatus_Character"))
        {
            foreach (var re in new[] { Handle1(), Handle2() })
            {
                var m = re.Match(text);
                if (m.Success) { _handle = m.Groups[1].Value; _handles.Add(_handle); break; }
            }
        }
        if (_playerId == null && _handle != null)
        {
            var i = text.IndexOf(_handle + "[", StringComparison.Ordinal);
            if (i >= 0)
            {
                var m = PlayerIdRe().Match(text[(i + _handle.Length)..]);
                if (m.Success) _playerId = m.Groups[1].Value;
            }
        }
        if (text.Contains("<Vehicle Control Flow>") && text.Contains("Local client node"))
        {
            var m = ControlRe().Match(text);
            if (m.Success)
            {
                _playerId ??= m.Groups[1].Value;
                var cls = m.Groups[2].Value;
                if (!AiRe().IsMatch(cls)) _flown[cls] = _flown.GetValueOrDefault(cls) + 1;
            }
        }
        else if (text.Contains("<AttachmentReceived>") && text.Contains("uba_prison_undersuit_01"))
        {
            var m = PrisonRe().Match(text);
            if (m.Success && (_handle == null || m.Groups[1].Value == _handle)) _prisonIds.Add(m.Groups[2].Value);
        }
        else if (text.Contains("<EndMission>"))
        {
            var m = MissionRe().Match(text);
            if (m.Success && (_handle == null || m.Groups[1].Value == _handle))
            {
                if (m.Groups[2].Value == "Complete") _stats["contracts_ok"]++;
                else if (m.Groups[2].Value == "Fail") _stats["contracts_fail"]++;
            }
        }
        else if (text.Contains("<Vehicle Destroyed>"))
        {
            var m = DestroyedRe().Match(text);
            if (m.Success)
            {
                if (_handle != null && m.Groups[3].Value == _handle && m.Groups[2].Value == "Combat") _stats["ships_destroyed"]++;
                if (_handle != null && m.Groups[3].Value == _handle && m.Groups[2].Value == "Collision") _stats["crashes"]++;
                if (m.Groups[1].Value != "0") _lostOwners.Add(m.Groups[1].Value);
            }
        }
        else if (text.Contains("<Actor Death>"))
        {
            var m = DeathRe().Match(text);
            if (m.Success && _handle != null)
            {
                if (m.Groups[1].Value == _handle) _stats["deaths"]++;
                else if (m.Groups[2].Value == _handle) _stats["kills"]++;
            }
        }
        else if (text.Contains("Quantum Drive Arrived - Arrived at Final Destination"))
        {
            long ms = 0;
            if (t.Success && DateTimeOffset.TryParse(t.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d))
                ms = d.ToUnixTimeMilliseconds();
            if (ms == 0 || ms - _lastQuantum > 5000) _stats["quantum"]++;
            _lastQuantum = ms;
        }
        var at = text.IndexOf("Added notification \"", StringComparison.Ordinal);
        if (at < 0) return;
        var n = NotifRe().Match(text);
        if (n.Success) Notification(n.Groups[1].Value);
        else _pendingStart = text[(at + "Added notification \"".Length)..];
    }

    /// <summary>Termine le fichier (notification coupée en fin de fichier).</summary>
    public void End()
    {
        if (_pendingStart != null) { Notification(PendingTrailRe().Replace(_pendingStart, "")); _pendingStart = null; }
    }

    /// <summary>Ligne à enregistrer dans profile_game_sessions (null tant que le fichier n'a pas d'heure).</summary>
    public JsonObject? Session(string profileId)
    {
        if (_start == null) return null;
        var stats = new JsonObject();
        foreach (var (k, v) in _stats) stats[k] = v;
        stats["prison"] = _prisonIds.Count;
        stats["ships_lost"] = _playerId != null ? _lostOwners.Count(o => o == _playerId) : 0;
        if (_flown.Count > 0) stats["ships_flown"] = new JsonObject(_flown.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value)));
        if (_lastTime != null) stats["night_seconds"] = NightSeconds(_start, _lastTime);
        if (_prisonIds.Count > 0) stats["prison_ids"] = new JsonArray(_prisonIds.Select(x => (JsonNode?)x).ToArray());
        stats["source"] = "programme";
        return new JsonObject
        {
            ["profile_id"] = profileId,
            ["started_at"] = _start,
            ["ended_at"] = _lastTime,
            ["game_version"] = _version,
            ["handle"] = _handles.FirstOrDefault(),
            ["stats"] = stats,
            ["imported_at"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture)
        };
    }

    private static readonly TimeZoneInfo Paris = FindParis();
    private static TimeZoneInfo FindParis()
    {
        foreach (var id in new[] { "Europe/Paris", "Romance Standard Time" })
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); } catch { /* id suivant */ }
        return TimeZoneInfo.Utc;
    }

    /// <summary>Temps passé entre minuit et 6 h (heure de Paris), comme sur le site.</summary>
    public static long NightSeconds(string startIso, string endIso)
    {
        if (!DateTimeOffset.TryParse(startIso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var sa) ||
            !DateTimeOffset.TryParse(endIso, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var sb)) return 0;
        long a = sa.ToUnixTimeMilliseconds(), b = sb.ToUnixTimeMilliseconds();
        if (!(b > a) || b - a > 172800000) return 0;
        long total = 0;
        for (var t = a; t < b;)
        {
            var local = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(t), Paris);
            var toNextHour = (60 - local.Minute) * 60000L - (t % 60000);
            var step = Math.Min(b - t, Math.Max(toNextHour, 1000));
            if (local.Hour < 6) total += step;
            t += step;
        }
        return (long)Math.Round(total / 1000.0);
    }

    /// <summary>Lit un fichier entier (anciennes sessions du dossier logbackups).</summary>
    public static SessionParser? ParseFile(string path)
    {
        try
        {
            var p = new SessionParser();
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var sr = new StreamReader(fs, Encoding.UTF8, true);
            string? line;
            while ((line = sr.ReadLine()) != null) p.Line(line);
            p.End();
            return p;
        }
        catch { return null; }
    }
}

/// <summary>
/// Envoi des sessions de jeu au site (fun stats du profil) :
/// la session en cours toutes les 5 minutes, et une fois les anciennes sessions du dossier logbackups.
/// Seulement si le joueur a choisi « Partager avec la corpo ».
/// </summary>
public sealed class SessionSync
{
    private static readonly string StatePath = Path.Combine(Settings.Folder, "sessions-envoyees.json");
    private readonly Func<IEnumerable<string>> _logs;
    private readonly HashSet<string> _sent;            // fichiers logbackups déjà envoyés (nom|taille)
    private string? _path, _key, _lastJson;
    private long _pos;
    private SessionParser _parser = new();
    private DateTime _lastUpload = DateTime.MinValue;
    private bool _busy;

    public int SentBackups => _sent.Count;

    public SessionSync(Func<IEnumerable<string>> logs)
    {
        _logs = logs;
        try { _sent = JsonSerializer.Deserialize<HashSet<string>>(File.ReadAllText(StatePath)) ?? new(); }
        catch { _sent = new(); }
    }

    private void SaveState()
    {
        try { File.WriteAllText(StatePath, JsonSerializer.Serialize(_sent)); } catch { /* sans importance */ }
    }

    /// <summary>Lit la suite du Game.log en cours ; envoie la session si elle a changé (au plus toutes les 5 min, sauf force).</summary>
    public async Task TickAsync(bool share, bool force = false)
    {
        if (_busy) return;
        _busy = true;
        try
        {
            ReadLive(out var finished);
            if (!share || !AuthService.SignedIn || AuthService.Profile == null) return;
            var rows = new List<JsonObject>();
            if (finished != null && finished.Session(AuthService.Profile.Id) is { } done) rows.Add(done);
            if (_parser.Session(AuthService.Profile.Id) is { } live)
            {
                var json = live["stats"]!.ToJsonString() + live["ended_at"];
                if (json != _lastJson && (force || finished != null || DateTime.UtcNow - _lastUpload > TimeSpan.FromMinutes(5)))
                {
                    rows.Add(live);
                    _lastJson = json;
                }
            }
            if (rows.Count == 0) return;
            await SiteApi.UpsertAsync("profile_game_sessions", "profile_id,started_at", rows);
            _lastUpload = DateTime.UtcNow;
        }
        catch (Exception ex) { Diagnostic.Log("Fun stats : " + ex.Message); _lastJson = null; }
        finally { _busy = false; }
    }

    /// <summary>Lit les lignes ajoutées au Game.log le plus récent. Nouveau fichier : la session précédente est rendue terminée.</summary>
    private void ReadLive(out SessionParser? finished)
    {
        finished = null;
        var path = _logs().Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        if (path == null) return;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var head = new byte[Math.Min(160, fs.Length)];
        fs.Read(head, 0, head.Length);
        var key = Encoding.UTF8.GetString(head).Split('\n')[0];
        if (path != _path || key != _key || fs.Length < _pos)
        {
            if (_parser.Start != null) { _parser.End(); finished = _parser; }
            _parser = new SessionParser();
            _path = path; _key = key; _pos = 0; _lastJson = null;
        }
        if (fs.Length <= _pos) return;
        // Lecture par morceaux de 1 Mo (un journal de plusieurs centaines de Mo ne passe plus en mémoire d'un coup)
        fs.Seek(_pos, SeekOrigin.Begin);
        var bytes = System.Buffers.ArrayPool<byte>.Shared.Rent(1024 * 1024);
        try
        {
            var end = fs.Length;
            while (_pos < end)
            {
                var read = fs.Read(bytes, 0, (int)Math.Min(bytes.Length, end - _pos));
                if (read <= 0) break;
                var cut = Array.LastIndexOf(bytes, (byte)'\n', read - 1);
                if (cut < 0)
                {
                    if (read < bytes.Length) break;          // ligne pas encore finie : on attend la suite
                    cut = read - 1;                          // ligne géante : coupée (jamais vue dans le journal du jeu)
                }
                var text = Encoding.UTF8.GetString(bytes, 0, cut + 1);
                foreach (var line in text.Split('\n')) if (line.Length > 0) _parser.Line(line.TrimEnd('\r'));
                _pos += cut + 1;
                fs.Seek(_pos, SeekOrigin.Begin);
            }
        }
        finally { System.Buffers.ArrayPool<byte>.Shared.Return(bytes); }
    }

    /// <summary>Anciennes sessions (dossier logbackups de chaque version du jeu) pas encore envoyées.</summary>
    public async Task<int> SyncBackupsAsync()
    {
        if (!AuthService.SignedIn || AuthService.Profile == null) return 0;
        var files = new List<FileInfo>();
        foreach (var log in _logs())
        {
            var dir = Path.Combine(Path.GetDirectoryName(log) ?? "", "logbackups");
            if (!Directory.Exists(dir)) continue;
            try { files.AddRange(new DirectoryInfo(dir).GetFiles("*.log")); } catch { /* dossier illisible */ }
        }
        var todo = files.Where(f => !_sent.Contains(Id(f))).OrderBy(f => f.LastWriteTimeUtc).ToList();
        if (todo.Count == 0) return 0;
        // Sessions déjà sur le site (import du site ou programme) : on ne les renvoie que si notre version va plus loin
        var known = new Dictionary<long, long>();
        try
        {
            using var doc = await SiteApi.GetAsync($"profile_game_sessions?select=started_at,ended_at&profile_id=eq.{AuthService.Profile.Id}&limit=10000");
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (!DateTimeOffset.TryParse(e.GetProperty("started_at").GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var st)) continue;
                var en = e.TryGetProperty("ended_at", out var ee) && ee.ValueKind == JsonValueKind.String
                    && DateTimeOffset.TryParse(ee.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var ed) ? ed.ToUnixTimeMilliseconds() : 0;
                known[st.ToUnixTimeMilliseconds()] = en;
            }
        }
        catch (Exception ex) { Diagnostic.Log("Fun stats (sessions connues) : " + ex.Message); return 0; }
        static long Ms(JsonNode? n) => n?.GetValue<string>() is string s && DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d.ToUnixTimeMilliseconds() : 0;
        var count = 0;
        var batch = new List<(FileInfo File, JsonObject Row)>();
        async Task Flush()
        {
            if (batch.Count == 0) return;
            await SiteApi.UpsertAsync("profile_game_sessions", "profile_id,started_at", batch.Select(b => b.Row).ToList());
            foreach (var b in batch) _sent.Add(Id(b.File));
            count += batch.Count;
            batch.Clear();
            SaveState();
        }
        foreach (var f in todo)
        {
            var row = await Task.Run(() => SessionParser.ParseFile(f.FullName)?.Session(AuthService.Profile.Id));
            if (row == null) { _sent.Add(Id(f)); continue; }   // fichier sans heure : rien à envoyer
            if (known.TryGetValue(Ms(row["started_at"]), out var end) && end >= Ms(row["ended_at"])) { _sent.Add(Id(f)); continue; }   // déjà complète sur le site
            batch.Add((f, row));
            if (batch.Count >= 50) await Flush();
        }
        await Flush();
        SaveState();
        return count;
    }

    private static string Id(FileInfo f) => $"{f.Name}|{f.Length}";
}
