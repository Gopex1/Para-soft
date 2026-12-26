using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ParallaxSignature;

/// <summary>
/// Lit en continu le fichier Game.log écrit par le jeu (lecture seule, sans le bloquer).
/// Le jeu recrée ce fichier à chaque lancement : le programme reprend là où il s'était
/// arrêté pour la même partie, et repart du début pour une nouvelle partie.
/// Il en tire : les raffinages terminés et des totaux pour les fun stats.
/// Le contenu du journal n'est jamais envoyé.
/// </summary>
public sealed partial class LogWatcher : IDisposable
{
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 2000 };
    private string? _path;
    private long _position;
    private string _partial = "";
    private string? _sessionKey;
    private bool _stateLoaded;

    // État de la partie en cours (pour les stats)
    private DateTime? _lastTime;
    private string? _currentSystem;
    private readonly HashSet<string> _shipsThisSession = new();
    private long? _playerEntityId;

    public string? Handle { get; private set; }
    /// <summary>Dernier vaisseau piloté par le joueur (d'après ses actions de navigation), ex. « DRAK Golem ».</summary>
    public string? CurrentShip { get; private set; }

    /* ------------------------------------------------------- blessures */
    /// <summary>Blessure d'une zone du corps : niveau de soin demandé (1 = le plus grave, 3 = le plus léger) et heure du jeu.</summary>
    public sealed record Injury(int Tier, DateTime At);
    public static readonly string[] InjuryZones = { "head", "torso", "leftArm", "rightArm", "leftLeg", "rightLeg" };
    private readonly Dictionary<string, Injury> _injuries = new();
    private bool _injuriesDirty;
    /// <summary>Blessures en cours (zone → blessure), d'après les notifications du casque et les soins au lit médical.</summary>
    public IReadOnlyDictionary<string, Injury> Injuries => _injuries;
    /// <summary>Les blessures ont changé (nouvelle blessure, soin au lit médical, effacement à la main).</summary>
    public event Action? InjuriesChanged;

    /// <summary>Efface une zone (ou toutes si null), par exemple après un soin au medgun que le jeu ne note pas.</summary>
    public void ClearInjuries(string? zone, bool notify = true)
    {
        var changed = zone == null ? _injuries.Count > 0 : _injuries.Remove(zone);
        if (zone == null) _injuries.Clear();
        if (!changed) return;
        _injuriesDirty = true;
        if (notify) { _injuriesDirty = false; SaveState(); InjuriesChanged?.Invoke(); }
    }

    /// <summary>« Left arm », « Jambe droite »… → clé de zone.</summary>
    public static string? ZoneOf(string text)
    {
        var t = text.ToLowerInvariant();
        bool left = t.Contains("left") || t.Contains("gauche"), right = t.Contains("right") || t.Contains("droit");
        if (t.Contains("head") || t.Contains("tête") || t.Contains("tete")) return "head";
        if (t.Contains("torso") || t.Contains("torse") || t.Contains("chest") || t.Contains("poitrine") || t.Contains("abdomen") || t.Contains("body") || t.Contains("corps")) return "torso";
        if (t.Contains("arm") || t.Contains("bras")) return left ? "leftArm" : right ? "rightArm" : null;
        if (t.Contains("leg") || t.Contains("jambe")) return left ? "leftLeg" : right ? "rightLeg" : null;
        return null;
    }

    /// <summary>« 3 Refinery Work Orders have been Completed at CRU-L1 Ambitious Dream Station », heure du jeu.</summary>
    public event Action<string, int, string, DateTime>? RefineryCompleted;
    /// <summary>Statistique : jour, nom, valeur à ajouter.</summary>
    public event Action<DateOnly, string, double>? Stat;
    public event Action<string>? HandleFound;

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
        var d = DefaultPaths.FirstOrDefault(File.Exists);
        if (d != null) return d;
        if (_found != null && File.Exists(_found)) return _found;
        // Recherche plus large, au plus une fois par minute (jeu installé ailleurs : F:\Jeux\…, dossier choisi dans le launcher…)
        if (DateTime.UtcNow - _lastScan < TimeSpan.FromMinutes(1)) return null;
        _lastScan = DateTime.UtcNow;
        try { _found = Search(); } catch { _found = null; }
        return _found;
    }

    private static string? _found;
    private static DateTime _lastScan = DateTime.MinValue;
    private static readonly string[] Channels = { "LIVE", "PTU", "EPTU", "TECH-PREVIEW", "HOTFIX" };

    /// <summary>
    /// Cherche le dossier du jeu : sur chaque disque (dossiers habituels), puis dans les fichiers du RSI Launcher
    /// qui notent le dossier d'installation. Lecture de fichiers uniquement, rien n'est demandé au jeu.
    /// </summary>
    private static string? Search()
    {
        var roots = new List<string>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
            var r = drive.RootDirectory.FullName;
            foreach (var parent in new[] { r, Path.Combine(r, "Program Files"), Path.Combine(r, "Program Files (x86)"), Path.Combine(r, "Games"), Path.Combine(r, "Jeux"), Path.Combine(r, "Jeux vidéo") })
            {
                roots.Add(Path.Combine(parent, "Roberts Space Industries", "StarCitizen"));
                roots.Add(Path.Combine(parent, "StarCitizen"));
                roots.Add(Path.Combine(parent, "Star Citizen", "StarCitizen"));
            }
        }
        // Dossiers notés par le RSI Launcher (réglages et journaux du launcher)
        var launcher = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "rsilauncher");
        if (Directory.Exists(launcher))
        {
            foreach (var f in Directory.EnumerateFiles(launcher, "*.*", SearchOption.AllDirectories)
                         .Where(f => f.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".log", StringComparison.OrdinalIgnoreCase))
                         .Where(f => new FileInfo(f).Length < 20_000_000).Take(40))
            {
                string text;
                try
                {
                    using var fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    using var rd = new StreamReader(fs);
                    text = rd.ReadToEnd();
                }
                catch { continue; }
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"[A-Za-z]:(?:\\\\|\\|/)[^""'\r\n<>|*?]{0,200}?StarCitizen", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    roots.Add(m.Value.Replace("\\\\", "\\").Replace('/', '\\'));
            }
        }
        return roots.Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(root => Channels.Select(ch => Path.Combine(root, ch, "Game.log")))
            .Where(File.Exists)
            .OrderByDescending(p => p.Contains(@"\LIVE\", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(File.GetLastWriteTimeUtc)
            .FirstOrDefault();
    }

    private static string StatePath => Path.Combine(Settings.Folder, "journal.json");

    public LogWatcher() => _timer.Tick += (_, _) => Poll();

    public void Start(string? path)
    {
        _path = path;
        _timer.Enabled = path != null;
        if (path != null) Poll();
    }

    public void Stop() => _timer.Enabled = false;

    /// <summary>Le journal du jeu a été trouvé et il est lu.</summary>
    public bool Watching => _timer.Enabled && _path != null;

    /* ------------------------------------------------------------ lecture */
    private sealed record SavedState(string? SessionKey, long Position, Dictionary<string, Injury>? Injuries = null, Dictionary<string, Gear>? Gear = null);

    /* ------------------------------------------------------------ équipement */
    /// <summary>Objet porté (lu dans les lignes « AttachmentReceived » du journal) : classe et emplacement actuel.</summary>
    public sealed record Gear(string Class, string Port, DateTime At);
    private readonly Dictionary<string, Gear> _gear = new();      // numéro de l'objet -> objet
    private bool _gearDirty;
    public event Action? GearChanged;
    public static readonly HashSet<string> GearPorts = new(StringComparer.OrdinalIgnoreCase)
    {
        "Armor_Helmet", "Armor_Torso", "Armor_Arms", "Armor_Legs", "Armor_Undersuit", "backpack",
        "wep_stocked_2", "wep_stocked_3", "wep_sidearm", "weapon_attach_hand_right", "weapon_attach_hand_left",
        "medPen_attach_1", "medPen_attach_2", "utility_attach_1", "utility_attach_2", "gadget_attach_1"
    };
    /// <summary>Équipement actuel : emplacement -> classe de l'objet.</summary>
    public IReadOnlyDictionary<string, string> Equipment
    {
        get
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var g in _gear.Values.OrderBy(g => g.At)) d[g.Port] = g.Class;
            return d;
        }
    }

    [GeneratedRegex(@"<AttachmentReceived> Player\[(?<p>[^\]]+)\] Attachment\[[^,\]]*, (?<cls>[^,\]]+), (?<id>\d+)\] Status\[[^\]]*\] Port\[(?<port>[^\]]+)\]")]
    private static partial Regex AttachRe();

    private void LoadState()
    {
        if (_stateLoaded) return;
        _stateLoaded = true;
        try
        {
            if (!File.Exists(StatePath)) return;
            var s = JsonSerializer.Deserialize<SavedState>(File.ReadAllText(StatePath));
            if (s == null) return;
            _sessionKey = s.SessionKey;
            _position = s.Position;
            if (s.Injuries != null) foreach (var kv in s.Injuries) if (InjuryZones.Contains(kv.Key)) _injuries[kv.Key] = kv.Value;
            if (s.Gear != null) foreach (var kv in s.Gear) _gear[kv.Key] = kv.Value;
        }
        catch { /* état illisible : on repart du début de la partie */ }
    }

    private void SaveState()
    {
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(StatePath, JsonSerializer.Serialize(new SavedState(_sessionKey, _position, new Dictionary<string, Injury>(_injuries), new Dictionary<string, Gear>(_gear))));
        }
        catch { /* sans importance */ }
    }

    private void Poll()
    {
        if (_path == null || !File.Exists(_path)) return;
        LoadState();
        try
        {
            using var fs = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (fs.Length == 0) return;

            // La première ligne (avec son heure) identifie la partie
            var head = new byte[Math.Min(160, fs.Length)];
            fs.Read(head, 0, head.Length);
            var key = Encoding.UTF8.GetString(head).Split('\n')[0].Trim();
            if (key != _sessionKey || fs.Length < _position)
            {
                _sessionKey = key;
                _position = 0;
                _partial = "";
                _lastTime = null;
                _currentSystem = null;
                _shipsThisSession.Clear();
                _playerEntityId = null;
                _newSession = true;
                // Les blessures restent d'une partie à l'autre (le jeu les garde, même après une mort)
            }
            if (fs.Length == _position) return;

            fs.Seek(_position, SeekOrigin.Begin);
            var want = (int)Math.Min(fs.Length - _position, 8 * 1024 * 1024);
            var buffer = System.Buffers.ArrayPool<byte>.Shared.Rent(want);   // tampon réutilisé (pas une nouvelle zone mémoire toutes les 2 s)
            string text;
            try
            {
                var read = fs.Read(buffer, 0, want);
                _position += read;
                text = _partial + Encoding.UTF8.GetString(buffer, 0, read);
            }
            finally { System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
            var lines = text.Split('\n');
            _partial = lines[^1];
            foreach (var line in lines.Take(lines.Length - 1)) ProcessLine(line.TrimEnd('\r'));
            SaveState();
            if (_injuriesDirty) { _injuriesDirty = false; InjuriesChanged?.Invoke(); }
            if (_gearDirty) { _gearDirty = false; GearChanged?.Invoke(); }
        }
        catch (IOException) { /* fichier momentanément indisponible */ }
        catch (UnauthorizedAccessException) { /* idem */ }
    }

    private bool _newSession;

    /* ------------------------------------------------------- analyse */
    [GeneratedRegex(@"^<(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d(?:\.\d+)?Z)>")]
    private static partial Regex TimeRe();

    [GeneratedRegex("Added notification \"(?<msg>[^\"]*)\"")]
    private static partial Regex NotificationRe();

    [GeneratedRegex(@"(?<n>\d+|an?|one)\s+Refinery Work Orders? ha(?:s|ve) been Completed at (?<station>.+?)\s*:?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex RefineryRe();

    [GeneratedRegex(@"Player\[(?<name>[^\]\s]+)\]")]
    private static partial Regex PlayerRe();

    [GeneratedRegex(@"<GameView Bind Player>.*?entityId=(?<id>\d+)")]
    private static partial Regex PlayerEntityRe();

    [GeneratedRegex(@"\|\s*(?<ship>[A-Z]{3,5}_[A-Za-z0-9_]+?)_\d{6,}\[\d+\]\|")]
    private static partial Regex NavShipRe();

    [GeneratedRegex(@"Player has selected point (?<target>\S+)")]
    private static partial Regex QuantumRe();

    [GeneratedRegex(@"Projected Start Location is (?<sys>[A-Za-z]+)")]
    private static partial Regex SystemRe();

    [GeneratedRegex(@"<Vehicle Destroyed> Vehicle '(?<veh>[^']+)' \[\d+\].*?\(owner player \[(?<owner>\d+)\], driver \[(?<driver>\d+)\]\).*?killer '(?<killer>[^']*)'")]
    private static partial Regex VehicleDestroyedRe();

    [GeneratedRegex(@"<Actor Death> CActor::Kill: '(?<victim>[^']+)' \[\d+\].*?killed by '(?<killer>[^']+)'")]
    private static partial Regex ActorDeathRe();

    // « Moderate Injury Detected - Left arm - Tier 2 Treatment Required » / « Blessure mineure détectée - Jambe droite - Traitement de niveau 3 requis »
    [GeneratedRegex(@"(?:Injury Detected|Blessure\s.*?d[ée]tect[ée]e)\s*-\s*(?<zone>.+?)\s*-\s*(?:Tier|Traitement de niveau|Niveau)\s*(?<t>[123])", RegexOptions.IgnoreCase)]
    private static partial Regex InjuryRe();

    [GeneratedRegex(@"<MED BED HEAL> Actor: (?<actor>[^\s(]+).*?head: (?<head>\w+) torso: (?<torso>\w+) leftArm: (?<leftArm>\w+) rightArm: (?<rightArm>\w+) leftLeg: (?<leftLeg>\w+) rightLeg: (?<rightLeg>\w+)")]
    private static partial Regex MedBedRe();

    private static readonly HashSet<string> Systems = new(StringComparer.OrdinalIgnoreCase) { "Stanton", "Pyro", "Nyx" };

    private void ProcessLine(string line)
    {
        var tm = TimeRe().Match(line);
        if (!tm.Success) return;
        if (!DateTime.TryParse(tm.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)) return;
        var day = DateOnly.FromDateTime(at.ToLocalTime());
        var fresh = DateTime.UtcNow - at < TimeSpan.FromHours(24);

        // Temps de jeu : écart entre deux lignes (au plus 5 minutes, sinon le jeu était en pause ou fermé)
        if (_newSession) { _newSession = false; Emit(day, "sessions", 1); }
        if (_lastTime is { } last)
        {
            var gap = (at - last).TotalMinutes;
            if (gap > 0 && gap <= 5) Emit(day, "playtime_min", gap);
        }
        _lastTime = at;

        // Pseudo en jeu
        if (Handle == null && line.Contains("<AttachmentReceived>", StringComparison.Ordinal) && PlayerRe().Match(line) is { Success: true } pm)
        {
            Handle = pm.Groups["name"].Value;
            HandleFound?.Invoke(Handle);
        }
        // Équipement : chaque objet posé sur un emplacement du personnage (armure, armes, arme en main)
        if (line.Contains("<AttachmentReceived>", StringComparison.Ordinal) && AttachRe().Match(line) is { Success: true } am
            && (Handle == null || am.Groups["p"].Value.Equals(Handle, StringComparison.OrdinalIgnoreCase)))
        {
            var id = am.Groups["id"].Value; var port = am.Groups["port"].Value;
            if (GearPorts.Contains(port))
            {
                // Un nouvel objet sur un emplacement d'armure remplace l'ancien
                if (port.StartsWith("Armor_", StringComparison.OrdinalIgnoreCase) || port.Equals("backpack", StringComparison.OrdinalIgnoreCase))
                    foreach (var k in _gear.Where(kv => kv.Value.Port.Equals(port, StringComparison.OrdinalIgnoreCase) && kv.Key != id).Select(kv => kv.Key).ToList()) _gear.Remove(k);
                _gear[id] = new Gear(am.Groups["cls"].Value, port, at);
                _gearDirty = true;
            }
            else if (_gear.Remove(id)) _gearDirty = true;   // l'objet est parti ailleurs (inventaire, caisse…)
            if (_gear.Count > 64) foreach (var k in _gear.OrderBy(kv => kv.Value.At).Take(_gear.Count - 64).Select(kv => kv.Key).ToList()) _gear.Remove(k);
        }
        if (_playerEntityId == null && PlayerEntityRe().Match(line) is { Success: true } pe && long.TryParse(pe.Groups["id"].Value, out var eid))
            _playerEntityId = eid;

        // Notifications du casque : raffinage, missions, zones
        if (line.Contains("SHUDEvent_OnNotification", StringComparison.Ordinal) && NotificationRe().Match(line) is { Success: true } nm)
        {
            var msg = nm.Groups["msg"].Value.Trim().TrimEnd(':').Trim();
            if (InjuryRe().Match(msg) is { Success: true } im && ZoneOf(im.Groups["zone"].Value) is { } zone)
            {
                // Une blessure qui s'aggrave (T3 → T2) remplace la précédente
                _injuries[zone] = new Injury(int.Parse(im.Groups["t"].Value, CultureInfo.InvariantCulture), at);
                _injuriesDirty = true;
                return;
            }
            if (RefineryRe().Match(msg) is { Success: true } rm)
            {
                var n = int.TryParse(rm.Groups["n"].Value, out var c) ? c : 1;
                Emit(day, "refinery_orders", n);
                if (fresh) RefineryCompleted?.Invoke(msg, n, rm.Groups["station"].Value.Trim(), at);
            }
            else if (Has(msg, "Contract Accepted", "Contrat accepté")) Emit(day, "missions_accepted", 1);
            else if (Has(msg, "Contract Complete", "Contrat terminé", "Contrat réussi", "Contrat accompli")) Emit(day, "missions_completed", 1);
            else if (Has(msg, "Contract Failed", "Contrat échoué", "Contract Abandoned", "Contrat abandonné")) Emit(day, "missions_failed", 1);
            else if (Has(msg, "Jurisdiction", "Juridiction")) Emit(day, "jurisdictions", 1);
            return;
        }

        // Soin au lit médical : le jeu indique chaque zone soignée
        if (line.Contains("<MED BED HEAL>", StringComparison.Ordinal) && MedBedRe().Match(line) is { Success: true } mb)
        {
            if (Handle == null || mb.Groups["actor"].Value.Equals(Handle, StringComparison.OrdinalIgnoreCase))
                foreach (var z in InjuryZones)
                    if (mb.Groups[z].Value.Equals("true", StringComparison.OrdinalIgnoreCase) && _injuries.Remove(z)) _injuriesDirty = true;
            return;
        }

        // Voyages : vaisseau piloté, sauts quantiques terminés, système
        if (line.Contains("[QuantumTravel]", StringComparison.Ordinal) || line.Contains("ItemNavigation", StringComparison.Ordinal))
        {
            // Seules les actions du joueur comptent (les autres lignes concernent aussi les vaisseaux garés autour)
            var player = line.Contains("Player Selected Quantum Target", StringComparison.Ordinal)
                      || line.Contains("Quantum Drive Arrived", StringComparison.Ordinal)
                      || line.Contains("Player Requested Fuel", StringComparison.Ordinal)
                      || line.Contains("<Calculate Route>", StringComparison.Ordinal);
            if (!player) return;
            if (NavShipRe().Match(line) is { Success: true } sm)
            {
                var ship = sm.Groups["ship"].Value.Replace('_', ' ');
                CurrentShip = Clip(ship, 60);
                if (_shipsThisSession.Add(ship)) Emit(day, "ship:" + Clip(ship, 60), 1);
            }
            if (line.Contains("Quantum Drive Arrived", StringComparison.Ordinal)) Emit(day, "quantum_jumps", 1);
            string? sys = null;
            if (QuantumRe().Match(line) is { Success: true } qm) sys = SystemOf(qm.Groups["target"].Value);
            else if (SystemRe().Match(line) is { Success: true } sy && Systems.Contains(sy.Groups["sys"].Value)) sys = SystemOf(sy.Groups["sys"].Value);
            if (sys != null && sys != _currentSystem)
            {
                _currentSystem = sys;
                Emit(day, "system:" + sys, 1);
            }
            return;
        }

        // Combat en vaisseau
        if (line.Contains("<Vehicle Destroyed>", StringComparison.Ordinal) && VehicleDestroyedRe().Match(line) is { Success: true } vd)
        {
            var killer = vd.Groups["killer"].Value;
            var npc = vd.Groups["veh"].Value.Contains("_AI_", StringComparison.OrdinalIgnoreCase) || vd.Groups["veh"].Value.Contains("_NPC", StringComparison.OrdinalIgnoreCase);
            var mine = _playerEntityId is { } me && (vd.Groups["owner"].Value == me.ToString() || vd.Groups["driver"].Value == me.ToString());
            if (mine) Emit(day, "ships_lost", 1);
            else if (Handle != null && killer.Equals(Handle, StringComparison.OrdinalIgnoreCase)) Emit(day, npc ? "ship_kills_npc" : "ship_kills_player", 1);
            return;
        }

        // Combat à pied
        if (line.Contains("<Actor Death>", StringComparison.Ordinal) && ActorDeathRe().Match(line) is { Success: true } ad && Handle != null)
        {
            var victim = ad.Groups["victim"].Value;
            var killer = ad.Groups["killer"].Value;
            if (victim.Equals(Handle, StringComparison.OrdinalIgnoreCase)) Emit(day, "deaths", 1);
            else if (killer.Equals(Handle, StringComparison.OrdinalIgnoreCase))
            {
                var npc = victim.Contains("NPC", StringComparison.OrdinalIgnoreCase) || victim.StartsWith("PU_", StringComparison.OrdinalIgnoreCase) || victim.Contains('_');
                Emit(day, npc ? "fps_kills_npc" : "fps_kills_player", 1);
            }
        }
    }

    private static string? SystemOf(string place)
    {
        if (place.Contains("stanton", StringComparison.OrdinalIgnoreCase)) return "Stanton";
        if (place.Contains("pyro", StringComparison.OrdinalIgnoreCase)) return "Pyro";
        if (place.Contains("nyx", StringComparison.OrdinalIgnoreCase)) return "Nyx";
        return null;
    }

    private static bool Has(string msg, params string[] words) => words.Any(w => msg.Contains(w, StringComparison.OrdinalIgnoreCase));
    private static string Clip(string s, int n) => s.Length > n ? s[..n] : s;
    private void Emit(DateOnly day, string metric, double value) => Stat?.Invoke(day, metric, value);

    public void Dispose() => _timer.Dispose();
}

/// <summary>
/// Totaux des fun stats en attente d'envoi (gardés sur le disque pour ne rien perdre),
/// envoyés au site toutes les 5 minutes si le membre a accepté le partage.
/// </summary>
public sealed class StatsCollector
{
    private readonly Dictionary<string, Dictionary<string, double>> _pending = new();   // jour → nom → valeur
    private static string FilePath => Path.Combine(Settings.Folder, "stats-en-attente.json");
    private readonly object _lock = new();

    public StatsCollector()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var saved = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, double>>>(File.ReadAllText(FilePath));
                if (saved != null) foreach (var kv in saved) _pending[kv.Key] = kv.Value;
            }
        }
        catch { /* fichier abîmé : on repart de zéro */ }
    }

    public void Add(DateOnly day, string metric, double value)
    {
        lock (_lock)
        {
            var key = day.ToString("yyyy-MM-dd");
            if (!_pending.TryGetValue(key, out var d)) _pending[key] = d = new();
            d[metric] = d.GetValueOrDefault(metric) + value;
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            string json;
            lock (_lock) json = JsonSerializer.Serialize(_pending);
            File.WriteAllText(FilePath, json);
        }
        catch { /* sans importance */ }
    }

    /// <summary>Envoie ce qui est en attente ; ce qui a été accepté par le site est retiré.</summary>
    public async Task<int> FlushAsync()
    {
        List<(string Day, Dictionary<string, double> Values)> batches;
        lock (_lock) batches = _pending.Select(kv => (kv.Key, new Dictionary<string, double>(kv.Value))).ToList();
        var sent = 0;
        foreach (var (dayKey, values) in batches)
        {
            if (values.Count == 0) continue;
            var day = DateOnly.Parse(dayKey, CultureInfo.InvariantCulture);
            // Le site n'accepte que les 3 derniers jours : au-delà, ces totaux sont abandonnés
            if (day < DateOnly.FromDateTime(DateTime.Today).AddDays(-3))
            {
                lock (_lock) _pending.Remove(dayKey);
                continue;
            }
            var rounded = values.Where(v => v.Value > 0).Take(80)
                .ToDictionary(v => v.Key, v => Math.Round(v.Value, 2));
            using var _ = await SiteApi.RpcAsync("stats_add", new { p_day = dayKey, p_values = rounded });
            lock (_lock)
            {
                if (_pending.TryGetValue(dayKey, out var current))
                {
                    foreach (var (k, v) in values)
                    {
                        current[k] = current.GetValueOrDefault(k) - v;
                        if (current[k] <= 0.0001) current.Remove(k);
                    }
                    if (current.Count == 0) _pending.Remove(dayKey);
                }
            }
            sent += rounded.Count;
        }
        Save();
        return sent;
    }

    public void Clear()
    {
        lock (_lock) _pending.Clear();
        Save();
    }
}
