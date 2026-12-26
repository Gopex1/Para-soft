using System.Drawing.Imaging;
using System.Globalization;
using System.Text.Json;

namespace ParallaxSignature;

/// <summary>Chef d'orchestre : icône près de l'horloge, touches, lecture, bandeau en jeu et fenêtre principale.</summary>
public sealed class TrayApp : ApplicationContext
{
    public const string SiteUrl = "https://parallax-solutions.org/espace/minage.html";
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    private readonly Settings _settings = Settings.Load();
    private readonly NotifyIcon _tray = new();
    private readonly HotkeyWindow _hotkeys = new();
    private readonly JoystickInput _joy = new();
    private string? _joyCapture;   // action en attente d'un bouton (Réglages)
    private bool _bindJoyCapture;  // page Binds : en attente d'un bouton de joystick
    private (int m, int r, int p) _bindJoyStart;

    private static readonly (string Name, int Id)[] Actions =
    {
        ("read", HotkeyWindow.ReadId), ("zone", HotkeyWindow.ZoneId), ("refinery", HotkeyWindow.RefineryId),
        ("value", HotkeyWindow.ValueId), ("valueZone", HotkeyWindow.ValueZoneId),
        ("sos", HotkeyWindow.SosId), ("cible", HotkeyWindow.CibleId), ("soins", HotkeyWindow.SoinsId), ("transport", HotkeyWindow.TransportId),
        ("readyYes", HotkeyWindow.ReadyYesId), ("readyNo", HotkeyWindow.ReadyNoId)
    };
    // Appel du chef de raid en attente de réponse
    private (string Raid, string Call, string Title, string By)? _pendingCall;
    private readonly HashSet<string> _callsSeen = new();
    // Alertes à la corpo : affichage par-dessus le jeu et historique
    private readonly AlertOverlayForm _alertOverlay = new();
    private readonly List<System.Text.Json.Nodes.JsonObject> _alertFeed = new();
    private List<object> _alertRaids = new();
    private DateTime _alertRaidsAt;
    private readonly OverlayForm _overlay = new();
    private readonly ValuePanelForm _valuePanel = new();
    // Télémétrie officielle du jeu
    private readonly TelemetryClient _telemetry = new();
    private readonly TelemetryPanelForm _telPanel = new();
    private readonly TelemetryAlerts _alerts = new();
    private readonly System.Windows.Forms.Timer _telTimer = new() { Interval = 250 };
    private readonly System.Windows.Forms.Timer _raidTimer = new() { Interval = 15000 };
    private int _telUiTick;
    private List<string> _telFailed = new();
    private List<string> _raidActive = new();
    private string? _raidLastSent;
    private DateTime _raidLastAt, _raidPauseUntil;
    private bool _raidBusy;
    private readonly System.Windows.Forms.Timer _valueTimer = new() { Interval = 1500 };
    private PriceBook? _prices;
    private readonly System.Windows.Forms.Timer _elevationTimer = new() { Interval = 10000 };
    private bool? _gameAdmin;
    private bool _elevationWarned;
    private ResultView? _lastShown;
    private bool _valueBusy;
    private long _valueHash;
    private int _valueMisses;
    private DateTime _valueLastOcr;
    private readonly LogWatcher _log = new();
    private readonly MainWindow _window;
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 6 * 60 * 60 * 1000 };
    private readonly List<RefineryEntry> _refinery = new();
    private ToolStripMenuItem _systemMenu = new("Système où vous êtes");
    private ToolStripMenuItem _readItem = new();
    private ToolStripMenuItem _zoneItem = new();
    private bool _busy;
    private bool _hiddenHintShown;
    private readonly bool _afterUpdate;

    // Connexion Discord (obligatoire)
    private string _authState = "checking";   // checking | ok | signed_out | offline | pending | refused | revoked | expired | forbidden
    private string? _authError;
    private bool _loggingIn;
    private readonly System.Windows.Forms.Timer _authTimer = new() { Interval = 3 * 60 * 60 * 1000 };

    // Raffinage relié au site et fun stats
    private readonly StatsCollector _stats = new();
    private readonly System.Windows.Forms.Timer _statsTimer = new() { Interval = 5 * 60 * 1000 };
    // Fun stats du site : sessions de jeu envoyées au fur et à mesure
    private readonly SessionSync _sessions;
    private readonly System.Windows.Forms.Timer _sessionTimer = new() { Interval = 60 * 1000 };
    private DateTime _nextBackupSync = DateTime.MinValue;
    private bool _backupBusy;
    // Corpo en direct
    private readonly System.Windows.Forms.Timer _presenceTimer = new() { Interval = 1000 };
    // Relais « Corpo en direct » (serveur de la corpo) : états échangés en direct, sans relire la base du site
    private readonly LiveRelay _relay = new();
    private string? _relayLast;
    private DateTime _relayAt;
    private bool _relayUiQueued;
    private System.Text.Json.Nodes.JsonArray? _corpoSnapshot;   // derniers états connus lus sur le site (membres hors ligne)
    private DateTime _corpoSnapshotAt;
    private bool _corpoView;   // page Corpo affichée dans la fenêtre
    private int _presenceTicks;
    private string? _presenceLast;
    private DateTime _presenceAt;
    private bool _presenceBusy;
    private List<object>? _commodities;      // minerais bruts (pour l'analyse de l'écran de raffinage)
    private List<string>? _terminals;        // raffineries
    private bool _readingRefinery;

    // Mises à jour
    private UpdateInfo? _update;
    private string _updateState = "idle";   // idle | checking | none | available | downloading | error
    private double _updateProgress;
    private string? _updateError;
    private string? _updateAutoNote;   // « installation à la fermeture du jeu »
    private bool _updateErrorVisible;   // une vérification automatique ratée ne s'affiche pas en bandeau
    private readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 60 * 60 * 1000 };
    // Mise à jour automatique en attente : installée dès que le jeu est fermé (vérifié toutes les 2 minutes)
    private readonly System.Windows.Forms.Timer _autoUpdateTimer = new() { Interval = 2 * 60 * 1000 };
    private bool _autoPending;

    public TrayApp(EventWaitHandle showEvent, bool afterUpdate, bool startup = false)
    {
        _afterUpdate = afterUpdate;
        _ = _overlay.Handle; // fenêtre du bandeau créée tout de suite : affichage instantané ensuite

        SignatureData.LoadLocal();
        History.Load();

        _tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        _tray.Text = "Parallax Signature";
        _tray.Visible = true;
        _tray.DoubleClick += (_, _) => _window!.ShowAndFocus();
        BuildMenu();

        _window = new MainWindow(this);
        GameScreen.MainWindowHandle = _window.Handle;
        Diagnostic.Enabled = _settings.Diagnostic;
        Diagnostic.Log($"Démarrage de Parallax Signature {Updater.Current} · {GameScreen.Describe()}");
        _window.Message += OnUiMessage;

        // Un second lancement (menu Démarrer, raccourci) affiche la fenêtre déjà ouverte
        ThreadPool.RegisterWaitForSingleObject(showEvent,
            (_, _) => _overlay.BeginInvoke(new Action(() => _window.ShowAndFocus())), null, Timeout.Infinite, false);

        // Raccourci dans le menu Démarrer (recherche Windows, épinglage à la barre des tâches)
        Shortcuts.Create(Shortcuts.StartMenuPath);
        if (File.Exists(Shortcuts.DesktopPath)) Shortcuts.Create(Shortcuts.DesktopPath);

        _hotkeys.Pressed += id => OnAction(id, "Touche");
        _joy.ButtonDown += (id, label) =>
        {
            if (_bindJoyCapture)
            {
                _bindJoyCapture = false;
                Diagnostic.Log($"Binds : bouton reçu de Windows → {label} ({id})");
                BindJoyCaptured(id, label);
                return;
            }
            if (_joyCapture is string which)
            {
                _joyCapture = null;
                _window.Post("joyCaptured", new { which, id, label });
                return;
            }
            foreach (var (name, actionId) in Actions)
                if (_settings.Joy.TryGetValue(name, out var b) && b.Id == id) { OnAction(actionId, "Bouton manette"); break; }
        };
        RegisterHotkeys();

        _log.RefineryCompleted += (msg, count, station, at) => _ = OnRefineryCompletedAsync(msg, station);
        _log.Stat += (day, metric, value) => { _stats.Add(day, metric, value); OnRaidStat(metric, value); };
        _log.HandleFound += handle =>
        {
            if (_settings.Handle == handle) return;
            _settings.Handle = handle;
            _settings.Save();
        };
        _log.InjuriesChanged += () =>
        {
            _window.Post("injuries", InjuryView());
            _ = PresenceTickAsync(true);
        };
        StartLogWatcher();
        _statsTimer.Tick += (_, _) => _ = FlushStatsAsync();
        _statsTimer.Start();
        _sessions = new SessionSync(() => TelemetrySetup.GameLogs(GameLogForSetup()));
        _sessionTimer.Tick += (_, _) =>
        {
            // Journal du jeu pas encore trouvé (jeu installé ailleurs, ou lancé pour la première fois) : on recherche chaque minute
            if (!_log.Watching)
            {
                StartLogWatcher();
                if (_log.Watching) { _nextBackupSync = DateTime.MinValue; PushState(); }
            }
            _ = SessionTickAsync();
            if (++_personalTick % 2 == 1) _ = PersonalRefineriesTickAsync();
        };
        _sessionTimer.Start();
        _presenceTimer.Tick += (_, _) =>
        {
            _ = PresenceTickAsync(false);
            // Raid en cours : sorties relues toutes les 5 min, équipages « raid seulement » toutes les 5 s page ouverte
            if (AuthService.SignedIn && _relay.Connected) _ = LoadRaidInfosAsync(false);
            if (_raidView) _ = LoadRaidCrewAsync();
            if (_raidView && _presenceTicks % 2 == 0 && _raidInfos.Count > 0) PostRaid();
            if (++_presenceTicks % 10 == 0 && !HoloStore.Ready) HoloStore.Init(LogWatcher.FindGameLog(_settings.GameLogPath));
        };
        _presenceTimer.Start();
        _relay.Changed += () =>
        {
            // Plusieurs mises à jour d'affilée : un seul rafraîchissement de l'affichage (au plus 4 par seconde)
            if (_relayUiQueued) return;
            _relayUiQueued = true;
            Task.Delay(250).ContinueWith(_ =>
            {
                try { _window.BeginInvoke(new Action(() => { _relayUiQueued = false; OnRelayChanged(); })); }
                catch { _relayUiQueued = false; }
            });
        };
        _relay.AlertReceived += a => { try { _window.BeginInvoke(new Action(() => OnAlertReceived(a))); } catch { /* fenêtre fermée */ } };
        _relay.AlertRefused += why => { try { _window.BeginInvoke(new Action(() => AlertRefusedToast(why))); } catch { } };
        _relay.OpsChanged += () => { try { _window.BeginInvoke(new Action(() => { if (_raidInfos.Count == 0) _ = LoadRaidInfosAsync(true); PostRaid(); CheckCalls(); })); } catch { } };
        _relay.OpRefused += why => { try { _window.BeginInvoke(new Action(() => Toast(why == "chef_ou_officiers" ? "Réservé au chef de la sortie et aux officiers." : "Action impossible (" + why + ").", "error"))); } catch { } };
        _relay.Start();
        _valueTimer.Tick += (_, _) => _ = AutoValueTickAsync();
        _valueTimer.Start();

        // Télémétrie officielle du jeu (si activée)
        _ = _telPanel.Handle;
        _telPanel.PlacementDone += OnPlacementDone;
        _telemetry.StatusChanged += () =>
        {
            try { _window.BeginInvoke(new Action(() => { if (_telemetry.Status != TelemetryStatus.Connected) _alerts.Reset(); PushState(); })); }
            catch { /* fenêtre fermée */ }
        };
        if (_settings.TelemetryEnabled) StartTelemetry();
        _telTimer.Tick += (_, _) => TelemetryTick();
        _telTimer.Start();
        _raidTimer.Tick += (_, _) => _ = RaidShareTickAsync(false);
        _raidTimer.Start();

        _ = RefreshDataAsync(false);
        _refresh.Tick += (_, _) => _ = RefreshDataAsync(false);
        _refresh.Start();

        // La fenêtre est toujours présente dans la barre des tâches (réduite si demandé)
        if ((_settings.StartMinimized || startup) && !afterUpdate) _window.WindowState = FormWindowState.Minimized;
        if (_settings.StartWithWindows == null) { _settings.StartWithWindows = true; _settings.Save(); }
        Startup.Apply(_settings.StartWithWindows == true);
        _window.Show();

        if (afterUpdate)
            _tray.ShowBalloonTip(6000, "Parallax Signature mis à jour", $"Version {Updater.Current} installée.", ToolTipIcon.Info);

        _elevationTimer.Tick += (_, _) => { CheckElevation(); FlushBinds(); };
        _elevationTimer.Start();
        Diagnostic.Log($"Droits : programme {(Elevation.SelfIsAdmin ? "administrateur" : "normal")}");

        _ = InitAuthAsync();
        _authTimer.Tick += (_, _) => _ = RecheckAuthAsync();
        _authTimer.Start();

        _updateTimer.Tick += (_, _) => _ = CheckUpdateAsync(false);
        _updateTimer.Start();
        _autoUpdateTimer.Tick += (_, _) => { if (_autoPending) TryAutoInstall(); };
        _autoUpdateTimer.Start();
        _ = Task.Delay(8000).ContinueWith(_ => _overlay.BeginInvoke(new Action(() => _ = CheckUpdateAsync(false))));
    }

    /* ================================================================ menu */
    private void BuildMenu()
    {
        var menu = new ContextMenuStrip();
        _readItem = new ToolStripMenuItem("", null, (_, _) => _ = ReadAsync(3));
        _zoneItem = new ToolStripMenuItem("", null, (_, _) => _ = TargetZoneAsync(3));
        _systemMenu = new ToolStripMenuItem("Système où vous êtes");
        menu.Items.Add(new ToolStripMenuItem("Ouvrir Parallax Signature", null, (_, _) => _window.ShowAndFocus()) { Font = new Font(menu.Font, FontStyle.Bold) });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_readItem);
        menu.Items.Add(_zoneItem);
        menu.Items.Add(_systemMenu);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Réglages", null, (_, _) => _window.ShowAndFocus("reglages")));
        menu.Items.Add(new ToolStripMenuItem("Rechercher une mise à jour", null, (_, _) => { _window.ShowAndFocus("apropos"); _ = CheckUpdateAsync(true); }));
        menu.Items.Add(new ToolStripMenuItem("Quitter", null, (_, _) => Quit()));
        menu.Opening += (_, _) => RefreshMenu();
        _tray.ContextMenuStrip = menu;
    }

    private void RefreshMenu()
    {
        _readItem.Text = $"Lire la signature ({Settings.KeyLabel(_settings.ReadKey, _settings.ReadModifiers)})";
        _zoneItem.Text = $"Cibler la zone ({Settings.KeyLabel(_settings.ZoneKey, _settings.ZoneModifiers)})";
        _systemMenu.DropDownItems.Clear();
        foreach (var sys in new[] { "" }.Concat(Systems()))
        {
            var item = new ToolStripMenuItem(sys == "" ? "Tous les systèmes" : sys) { Checked = _settings.StarSystem == sys };
            item.Click += (_, _) => { _settings.StarSystem = sys; _settings.Save(); PushState(); };
            _systemMenu.DropDownItems.Add(item);
        }
    }

    private static IEnumerable<string> Systems() =>
        SignatureData.Current.SelectMany(o => o.Systems ?? Array.Empty<string>()).Distinct().OrderBy(s => s);

    private List<string> RegisterHotkeys()
    {
        var problems = new List<string>();
        if (!_hotkeys.Register(HotkeyWindow.ReadId, _settings.ReadModifiers, _settings.ReadKey))
            problems.Add(Settings.KeyLabel(_settings.ReadKey, _settings.ReadModifiers));
        if (!_hotkeys.Register(HotkeyWindow.ZoneId, _settings.ZoneModifiers, _settings.ZoneKey))
            problems.Add(Settings.KeyLabel(_settings.ZoneKey, _settings.ZoneModifiers));
        if (!_hotkeys.Register(HotkeyWindow.RefineryId, _settings.RefineryModifiers, _settings.RefineryKey))
            problems.Add(Settings.KeyLabel(_settings.RefineryKey, _settings.RefineryModifiers));
        if (!_hotkeys.Register(HotkeyWindow.ValueId, _settings.ValueModifiers, _settings.ValueKey))
            problems.Add(Settings.KeyLabel(_settings.ValueKey, _settings.ValueModifiers));
        if (!_hotkeys.Register(HotkeyWindow.ValueZoneId, _settings.ValueZoneModifiers, _settings.ValueZoneKey))
            problems.Add(Settings.KeyLabel(_settings.ValueZoneKey, _settings.ValueZoneModifiers));
        foreach (var (id, key, mods) in new[] { (HotkeyWindow.SosId, _settings.SosKey, _settings.SosModifiers), (HotkeyWindow.CibleId, _settings.CibleKey, _settings.CibleModifiers),
                     (HotkeyWindow.SoinsId, _settings.SoinsKey, _settings.SoinsModifiers), (HotkeyWindow.TransportId, _settings.TransportKey, _settings.TransportModifiers),
                     (HotkeyWindow.ReadyYesId, _settings.ReadyYesKey, _settings.ReadyYesModifiers), (HotkeyWindow.ReadyNoId, _settings.ReadyNoKey, _settings.ReadyNoModifiers) })
            if (!_hotkeys.Register(id, mods, key)) problems.Add(Settings.KeyLabel(key, mods));
        if (problems.Count > 0)
            _tray.ShowBalloonTip(8000, "Touche déjà utilisée",
                $"{string.Join(", ", problems)} est déjà pris par un autre programme. Choisissez une autre touche dans les réglages.", ToolTipIcon.Warning);
        return problems;
    }

    private void StartLogWatcher()
    {
        // Le journal sert au raffinage et aux stats : il est lu dès qu'il est trouvé
        var path = LogWatcher.FindGameLog(_settings.GameLogPath);
        _log.Start(path);
        HoloStore.Init(path);
        // Trouvé ailleurs que dans les dossiers habituels : on le retient pour les prochains démarrages
        if (path != null && !string.Equals(path, _settings.GameLogPath, StringComparison.OrdinalIgnoreCase)
            && !LogWatcher.DefaultPaths.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            _settings.GameLogPath = path;
            _settings.Save();
        }
    }

    public void NotifyHidden()
    {
        if (_hiddenHintShown) return;
        _hiddenHintShown = true;
        _tray.ShowBalloonTip(5000, "Parallax Signature reste actif",
            $"La fenêtre est réduite dans la barre des tâches : {Settings.KeyLabel(_settings.ReadKey, _settings.ReadModifiers)} fonctionne toujours en jeu. Pour quitter : bouton « Quitter le programme » ou clic droit sur l’icône près de l’horloge.", ToolTipIcon.Info);
    }

    /* ============================================================ interface */
    private void PushState()
    {
        var logPath = LogWatcher.FindGameLog(_settings.GameLogPath);
        var profile = AuthService.Profile;
        _window.Post("state", new
        {
            auth = new
            {
                state = _authState,
                message = _authError ?? AuthService.AccessMessage(_authState, profile),
                busy = _loggingIn || _authState == "checking",
                name = profile?.DisplayName,
                avatar = profile?.AvatarUrl,
                grade = profile?.Grade
            },
            appVersion = typeof(TrayApp).Assembly.GetName().Version?.ToString(3) ?? "",
            settings = new
            {
                readKey = _settings.ReadKey, readModifiers = _settings.ReadModifiers,
                readLabel = Settings.KeyLabel(_settings.ReadKey, _settings.ReadModifiers),
                zoneKey = _settings.ZoneKey, zoneModifiers = _settings.ZoneModifiers,
                zoneLabel = Settings.KeyLabel(_settings.ZoneKey, _settings.ZoneModifiers),
                starSystem = _settings.StarSystem,
                overlayPosition = _settings.OverlayPosition,
                overlaySeconds = _settings.OverlaySeconds,
                refineryAlerts = _settings.RefineryAlerts,
                diagnostic = _settings.Diagnostic,
                startMinimized = _settings.StartMinimized,
                startWithWindows = _settings.StartWithWindows == true,
                openOnGameStart = _settings.OpenOnGameStart,
                refineryKey = _settings.RefineryKey, refineryModifiers = _settings.RefineryModifiers,
                refineryLabel = Settings.KeyLabel(_settings.RefineryKey, _settings.RefineryModifiers),
                valueKey = _settings.ValueKey, valueModifiers = _settings.ValueModifiers,
                valueLabel = Settings.KeyLabel(_settings.ValueKey, _settings.ValueModifiers),
                valueZoneKey = _settings.ValueZoneKey, valueZoneModifiers = _settings.ValueZoneModifiers,
                valueZoneLabel = Settings.KeyLabel(_settings.ValueZoneKey, _settings.ValueZoneModifiers),
                valueAuto = _settings.ValueAuto,
                sosKey = _settings.SosKey, sosModifiers = _settings.SosModifiers, sosLabel = Settings.KeyLabel(_settings.SosKey, _settings.SosModifiers),
                cibleKey = _settings.CibleKey, cibleModifiers = _settings.CibleModifiers, cibleLabel = Settings.KeyLabel(_settings.CibleKey, _settings.CibleModifiers),
                soinsKey = _settings.SoinsKey, soinsModifiers = _settings.SoinsModifiers, soinsLabel = Settings.KeyLabel(_settings.SoinsKey, _settings.SoinsModifiers),
                transportKey = _settings.TransportKey, transportModifiers = _settings.TransportModifiers, transportLabel = Settings.KeyLabel(_settings.TransportKey, _settings.TransportModifiers),
                alertsInGame = _settings.AlertsInGame,
                callVolume = _settings.CallSoundVolume,
                sosVolume = _settings.SosSoundVolume,
                helmetVolume = _settings.HelmetSoundVolume,
                readyYesKey = _settings.ReadyYesKey, readyYesModifiers = _settings.ReadyYesModifiers, readyYesLabel = Settings.KeyLabel(_settings.ReadyYesKey, _settings.ReadyYesModifiers),
                readyNoKey = _settings.ReadyNoKey, readyNoModifiers = _settings.ReadyNoModifiers, readyNoLabel = Settings.KeyLabel(_settings.ReadyNoKey, _settings.ReadyNoModifiers),
                joy = Actions.ToDictionary(a => a.Name, a => _settings.Joy.TryGetValue(a.Name, out var jb) ? jb.Label : null),
                refineMethod = _settings.RefineMethod,
                shareStats = _settings.ShareStats,
                shareLive = _settings.ShareLive,
                autoUpdate = _settings.AutoUpdate,
                shareRaidStats = _shareRaidStats,
                shareBalance = _settings.ShareBalance,
                corpoCards = _settings.CorpoCards ?? new List<string> { "hydrogene", "carb_q", "leurres", "brouilleurs", "solde", "medpens", "medgun" },
                handle = _settings.Handle
            },
            systems = Systems().ToList(),
            zoneSet = _settings.Zones.Count > 0,
            elevation = new { gameAdmin = _gameAdmin == true, selfAdmin = Elevation.SelfIsAdmin, mismatch = _gameAdmin == true && !Elevation.SelfIsAdmin },
            resultZones = _settings.ResultZones.OrderByDescending(z => z.LastUsed).Select(z => z.Ship == "" ? "Vaisseau non identifié" : z.Ship).ToArray(),
            refineMethods = RockValuer.Methods.Select(m => new { name = m.Name, yieldPct = m.Yield }).ToArray(),
            zones = _settings.Zones.OrderByDescending(z => z.LastUsed).Select(z => z.Ship == "" ? "Vaisseau non identifié" : z.Ship).ToArray(),
            currentShip = CurrentShip(),
            telemetry = TelemetryState(),
            injuries = InjuryView(),
            ocr = Reader.Available,
            data = new
            {
                version = SignatureData.GameVersion,
                count = SignatureData.Current.Count,
                updatedAt = SignatureData.UpdatedAt?.ToString("g", Fr),
                ores = SignatureData.Current.Where(o => o.Type == "ship").OrderBy(o => o.Name)
                    .Select(o => new { name = o.Name, signature = o.Signature, systems = o.Systems ?? Array.Empty<string>() })
            },
            log = new { path = logPath ?? _settings.GameLogPath, found = logPath != null },
            history = History.Items.Take(40),
            refinery = _refinery.Take(30)
        });
    }

    private void OnUiMessage(string type, JsonElement m)
    {
        switch (type)
        {
            case "ready":
                PushState();
                PushUpdate();
                if (_afterUpdate) Toast($"Mise à jour installée : version {Updater.Current}.", "success");
                break;
            case "refinerySave":
                _ = SaveRefineryOrderAsync(m);
                break;
            case "refineryComplete":
                if (m.TryGetProperty("splitId", out var rs) && rs.GetString() is { } rsid)
                    _ = CompleteRefineryAsync(rsid, m.TryGetProperty("station", out var rst) ? rst.GetString() ?? "" : "", null);
                break;
            case "readRefinery":
                _ = ReadRefineryScreenAsync(3);
                break;
            case "setCorpoCards":
                if (m.TryGetProperty("cards", out var cc) && cc.ValueKind == JsonValueKind.Array)
                {
                    _settings.CorpoCards = cc.EnumerateArray().Select(e => e.GetString() ?? "").Where(id => id.Length is > 0 and < 120).Distinct().Take(12).ToList();
                    _settings.Save();
                    PushState();
                }
                break;
            case "clearInjury":
                _log.ClearInjuries(m.TryGetProperty("zone", out var cz) && cz.ValueKind == JsonValueKind.String ? cz.GetString() : null);
                break;
            case "corpoLoad":
                _ = LoadCorpoAsync();
                break;
            case "corpoView":
                _corpoView = m.TryGetProperty("on", out var cvOn) && cvOn.ValueKind == JsonValueKind.True;
                if (_corpoView) _ = LoadCorpoAsync();
                break;
            case "setShareBalance":
                _settings.ShareBalance = m.TryGetProperty("on", out var sb) && sb.ValueKind == JsonValueKind.True;
                _settings.Save();
                if (_settings.ShareLive) _ = PresenceTickAsync(true);
                PushState();
                break;
            case "sendAlert":
                {
                    var al = new Dictionary<string, object?>();
                    foreach (var name in new[] { "kind", "preset", "text", "raid", "raid_id" })
                        if (m.TryGetProperty(name, out var av) && av.ValueKind == JsonValueKind.String) al[name] = av.GetString();
                    if (m.TryGetProperty("ttl", out var tt) && tt.ValueKind == JsonValueKind.Number) al["ttl"] = tt.GetInt32();
                    if (m.TryGetProperty("to", out var to) && to.ValueKind == JsonValueKind.Array)
                        al["to"] = to.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).Take(200).ToArray();
                    _ = SendAlertAsync(al);
                }
                break;
            case "setSosVolume":
                _settings.SosSoundVolume = m.TryGetProperty("value", out var sv) && sv.ValueKind == JsonValueKind.Number ? Math.Clamp(sv.GetInt32(), 0, 100) : _settings.SosSoundVolume;
                _settings.Save();
                if (m.TryGetProperty("test", out var stt) && stt.ValueKind == JsonValueKind.True) PlaySosMorse();
                PushState();
                break;
            case "setHelmetVolume":
                _settings.HelmetSoundVolume = m.TryGetProperty("value", out var hv) && hv.ValueKind == JsonValueKind.Number ? Math.Clamp(hv.GetInt32(), 0, 100) : _settings.HelmetSoundVolume;
                _settings.Save();
                if (_helmetPlaying) { _helmetPlaying = false; HelmetSound(true); }   // alarme en cours : nouveau volume tout de suite
                if (m.TryGetProperty("test", out var ht) && ht.ValueKind == JsonValueKind.True && !_helmetPlaying) PlaySound("helmet-alert.wav", _settings.HelmetSoundVolume);
                PushState();
                break;
            case "setCallVolume":
                _settings.CallSoundVolume = m.TryGetProperty("value", out var cv) && cv.ValueKind == JsonValueKind.Number ? Math.Clamp(cv.GetInt32(), 0, 100) : _settings.CallSoundVolume;
                _settings.Save();
                if (m.TryGetProperty("test", out var ct) && ct.ValueKind == JsonValueKind.True) PlayCallHorn();
                PushState();
                break;
            case "setAlertsInGame":
                _settings.AlertsInGame = m.TryGetProperty("on", out var aig) && aig.ValueKind == JsonValueKind.True;
                _settings.Save();
                PushState();
                break;
            case "raidView":
                _raidView = m.TryGetProperty("on", out var rvOn) && rvOn.ValueKind == JsonValueKind.True;
                if (_raidView) { _ = LoadRaidInfosAsync(true); PostRaid(); }
                break;
            case "raidOp":
                {
                    var rid = m.TryGetProperty("raid", out var rr) ? rr.GetString() : null;
                    var act = m.TryGetProperty("action", out var ra) ? ra.GetString() : null;
                    var ph = m.TryGetProperty("phase", out var rp) && rp.ValueKind == JsonValueKind.String ? rp.GetString() : null;
                    if (act == "answer") { AnswerCall(m.TryGetProperty("answer", out var an) ? an.GetString() ?? "pas_pret" : "pas_pret"); break; }
                    if (rid != null && act != null) _ = Task.Run(async () =>
                    {
                        var err = await _relay.SendOpAsync(rid, act, ph);
                        if (err != null) _window.BeginInvoke(new Action(() => Toast(err == "chef_ou_officiers" ? "Réservé au chef de la sortie et aux officiers." : err == "relais_injoignable" ? "Relais de la corpo injoignable." : "Action impossible (" + err + ").", "error")));
                    });
                }
                break;
            case "alertsLoad":
                _ = LoadAlertRaidsAsync();
                PostAlerts();
                break;
            case "setRaidStats":
            {
                _ = SetRaidStatsAsync(m.TryGetProperty("on", out var rso) && rso.ValueKind == JsonValueKind.True);
                break;
            }
            case "setAutoUpdate":
                _settings.AutoUpdate = m.TryGetProperty("on", out var au) && au.ValueKind == JsonValueKind.True;
                _settings.Save();
                if (_settings.AutoUpdate) TryAutoInstall(); else { _autoPending = false; _updateAutoNote = null; }
                PushState();
                PushUpdate();
                break;
            case "setShareLive":
                _settings.ShareLive = m.TryGetProperty("on", out var sl) && sl.ValueKind == JsonValueKind.True;
                _settings.Save();
                if (_settings.ShareLive) _ = PresenceTickAsync(true);
                else if (AuthService.SignedIn)
                {
                    _ = _relay.SendAsync(new { t = "p", p = new { stop = true } });
                    _relayLast = null;
                }
                PushState();
                _ = LoadCorpoAsync();
                break;
            case "siteTicket":
                _ = SiteTicketAsync(m.TryGetProperty("next", out var sn) ? sn.GetString() : null);
                break;
            case "siteMenu":
                _ = SiteMenuAsync();
                break;
            case "statsLoad":
                _ = LoadStatsAsync();
                break;
            case "gearLoad":
                _ = LoadGearAsync();
                break;
            case "cassableApi":
                _ = CassableApiAsync(m);
                break;
            case "syncStatsNow":
                _ = SyncStatsNowAsync();
                break;
            case "setShareStats":
                _settings.ShareStats = m.TryGetProperty("on", out var share) && share.GetBoolean();
                _settings.Save();
                if (_settings.ShareStats == true) _ = FlushStatsAsync();
                PushState();
                _ = LoadStatsAsync();
                break;
            case "login":
                _ = LoginAsync();
                break;
            case "logout":
                _ = LogoutAsync();
                break;
            case "retryAuth":
                _ = InitAuthAsync();
                break;
            case "checkUpdate":
                _ = CheckUpdateAsync(true);
                break;
            case "installUpdate":
                _ = InstallUpdateAsync();
                break;
            case "binds":
                HandleBinds(m);
                break;
            case "extractFonts":
                if (AuthService.Profile?.Grade != "direction") break;
                Toast("Recherche des polices dans les fichiers du jeu…", "info");
                _ = Task.Run(() =>
                {
                    string r;
                    try { r = HoloStore.ExtractFonts(LogWatcher.FindGameLog(_settings.GameLogPath)); }
                    catch (Exception ex) { r = "Échec : " + ex.Message; }
                    Diagnostic.Log("Polices : " + r);
                    try { _window.BeginInvoke(new Action(() => Toast(r, r.StartsWith("Échec") ? "error" : "success"))); } catch { }
                });
                break;
            case "desktopShortcut":
                Toast(Shortcuts.Create(Shortcuts.DesktopPath) ? "Raccourci créé sur le bureau." : "Impossible de créer le raccourci.",
                    File.Exists(Shortcuts.DesktopPath) ? "success" : "error");
                break;
            case "read":
                _ = ReadAsync(3);
                break;
            case "targetZone":
                _ = TargetZoneAsync(3);
                break;
            case "decode":
                var raw = new string((m.TryGetProperty("value", out var v) ? v.GetString() ?? "" : "").Where(char.IsDigit).ToArray());
                if (int.TryParse(raw, out var n) && n >= 100)
                {
                    var view = Presenter.Describe(n, 0, 0, _settings.StarSystem, "manuel");
                    _window.Post("result", new { view, preview = (string?)null, store = m.TryGetProperty("store", out var st) && st.GetBoolean(),
                        image = view.OreName != null ? _prices?.ImageFor(view.OreName) : null });
                    if (m.TryGetProperty("store", out var st2) && st2.GetBoolean()) { History.Add(view); PushState(); }
                }
                else _window.Post("result", new { view = (ResultView?)null, preview = (string?)null, store = false });
                break;
            case "setSystem":
                _settings.StarSystem = m.TryGetProperty("system", out var s) ? s.GetString() ?? "" : "";
                _settings.Save();
                PushState();
                break;
            case "saveSettings":
                ApplySettings(m);
                break;
            case "targetResults":
                _ = TargetResultsAsync(3);
                break;
            case "clearResultZones":
                _settings.ResultZones.Clear();
                _settings.Save();
                _valuePanel.Hide();
                PushState();
                Toast("Zones du panneau RESULTS effacées.", "success");
                break;
            case "clearZones":
                _settings.Zones.Clear();
                _settings.Save();
                PushState();
                Toast("Zones effacées : ciblez à nouveau la signature dans chaque vaisseau.", "success");
                break;
            case "hotkeyCapture":
                if (m.TryGetProperty("on", out var on) && on.GetBoolean())
                {
                    _hotkeys.Register(HotkeyWindow.ReadId, 0, 0);   // touches libérées pendant la saisie
                    _hotkeys.Register(HotkeyWindow.ZoneId, 0, 0);
                    _hotkeys.Register(HotkeyWindow.RefineryId, 0, 0);
                    _hotkeys.Register(HotkeyWindow.ValueId, 0, 0);
                    _hotkeys.Register(HotkeyWindow.ValueZoneId, 0, 0);
                }
                else RegisterHotkeys();
                break;
            case "joyCapture":
                _joyCapture = m.TryGetProperty("which", out var jw) ? jw.GetString() : null;
                if (_joyCapture == null) break;
                if (!_joy.Available) { _joyCapture = null; Toast("Windows ne donne pas accès aux manettes sur ce PC.", "error"); }
                break;
            case "joyCancel":
                _joyCapture = null;
                break;
            case "browseLog":
                using (var dlg = new OpenFileDialog { Filter = "Game.log|Game.log|Fichiers journal|*.log", Title = "Choisir le fichier Game.log (dossier StarCitizen\\LIVE)" })
                {
                    if (dlg.ShowDialog(_window) == DialogResult.OK)
                    {
                        _settings.GameLogPath = dlg.FileName;
                        _settings.Save();
                        StartLogWatcher();
                    }
                }
                PushState();
                break;
            case "setTelemetry":
                SetTelemetry(m.TryGetProperty("key", out var tk) ? tk.GetString() ?? "" : "", m.TryGetProperty("on", out var tOn) && tOn.ValueKind == JsonValueKind.True);
                break;
            case "openGameFolder":
                {
                    var folder = m.TryGetProperty("path", out var gp) ? gp.GetString() : null;
                    if (folder != null && TelemetrySetup.ChannelFolders(LogWatcher.FindGameLog(_settings.GameLogPath) ?? _settings.GameLogPath).Contains(folder, StringComparer.OrdinalIgnoreCase))
                        System.Diagnostics.Process.Start("explorer.exe", folder);
                    break;
                }
            case "setTelemetryPassphrase":
                {
                    var pass = m.TryGetProperty("value", out var pv) ? pv.GetString()?.Trim() : null;
                    _settings.TelemetryPassphrase = string.IsNullOrEmpty(pass) ? null : pass;
                    _settings.Save();
                    Toast(_settings.TelemetryPassphrase == null ? "Phrase de passe effacée : le programme la reprend dans le profil du jeu." : "Phrase de passe enregistrée.", "success");
                    PushState();
                    break;
                }
            case "placeCards":
                StartPlacement();
                break;
            case "placeCardsDone":
                _telPanel.FinishPlacement(m.TryGetProperty("save", out var pls) && pls.ValueKind == JsonValueKind.True);
                break;
            case "resetCardPositions":
                _settings.TelemetryPositions = new();
                _settings.Save();
                Toast("Cartes remises dans le coin choisi.", "success");
                PushState();
                break;
            case "setOverlay":
                {
                    if (m.TryGetProperty("cards", out var oc) && oc.ValueKind == JsonValueKind.Array)
                        _settings.TelemetryCards = oc.EnumerateArray().Select(e => e.GetString() ?? "").Where(id => id.Length > 0 && id.Length < 120).Distinct().Take(24).ToList();
                    if (m.TryGetProperty("style", out var os) && os.GetString() is string ovStyle && ovStyle is "mini-fond" or "mini-transparent" or "jauge-fond" or "jauge-transparent")
                        _settings.TelemetryStyle = ovStyle;
                    if (m.TryGetProperty("corner", out var oco) && oco.GetString() is string co && co is "bas-gauche" or "bas-droite" or "haut-gauche" or "haut-droite")
                        _settings.TelemetryCorner = co;
                    if (m.TryGetProperty("scale", out var osc) && osc.TryGetInt32(out var sc)) _settings.TelemetryScale = Math.Clamp(sc, 60, 200);
                    if (m.TryGetProperty("opacity", out var oop) && oop.TryGetInt32(out var opv)) _settings.TelemetryOpacity = Math.Clamp(opv, 30, 100);
                    if (m.TryGetProperty("cardBg", out var obg) && obg.TryGetInt32(out var bgv)) _settings.TelemetryCardBg = Math.Clamp(bgv, 0, 100);
                    if (m.TryGetProperty("corpoMode", out var ocm) && ocm.GetString() is string cm && cm is "vignettes" or "raid") _settings.CorpoOverlayMode = cm;
                    if (m.TryGetProperty("corpoCols", out var occ) && occ.TryGetInt32(out var ccols)) _settings.CorpoRaidColumns = Math.Clamp(ccols, 1, 3);
                    if (m.TryGetProperty("corpoScale", out var ocs) && ocs.TryGetInt32(out var cscale)) { _settings.CorpoTileScale = Math.Clamp(cscale, 60, 250); _telPanel.CorpoScale = _settings.CorpoTileScale; }
                    _settings.Save();
                    PushState();
                    break;
                }
            case "copyTelemetryLine":
                try { Clipboard.SetText(TelemetrySetup.Line); Toast("Ligne copiée.", "success"); } catch { /* presse-papiers occupé */ }
                break;
            case "openDiagnostic":
                Directory.CreateDirectory(Diagnostic.Folder);
                System.Diagnostics.Process.Start("explorer.exe", Diagnostic.Folder);
                break;
            case "setDiagnostic":
                _settings.Diagnostic = m.TryGetProperty("on", out var dOn) && dOn.GetBoolean();
                Diagnostic.Enabled = _settings.Diagnostic;
                _settings.Save();
                Diagnostic.Log($"Mode diagnostic activé · Parallax Signature {Updater.Current} · {GameScreen.Describe()} · touche lecture {Settings.KeyLabel(_settings.ReadKey, _settings.ReadModifiers)} · {_settings.Zones.Count} zone(s) · connecté : {AuthService.SignedIn}");
                Toast(_settings.Diagnostic ? "Mode diagnostic activé : refaites une lecture en jeu." : "Mode diagnostic désactivé.", "success");
                PushState();
                break;
            case "exportDiagnostic":
                try
                {
                    var zip = Diagnostic.ExportToDesktop();
                    if (zip == null) Toast("Rien à envoyer : activez le mode diagnostic puis faites une lecture en jeu.", "error");
                    else
                    {
                        System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{zip}\"");
                        Toast("« Parallax diagnostic.zip » est sur votre Bureau : envoyez-le sur Discord.", "success");
                    }
                }
                catch (Exception ex) { Toast("Export impossible : " + ex.Message, "error"); }
                break;
            case "clearDiagnostic":
                Diagnostic.Clear();
                Toast("Images de diagnostic effacées.", "success");
                break;
            case "clearHistory":
                History.Clear();
                PushState();
                break;
            case "refreshData":
                _ = RefreshDataAsync(true);
                break;
            case "openUrl":
                if (m.TryGetProperty("url", out var u) && u.GetString() is { } url && url.StartsWith("https://")) OpenUrl(url);
                break;
            case "restartAdmin":
                if (Elevation.RestartAsAdmin()) Quit();
                else Toast("Relance annulée : Windows n’a pas reçu la confirmation.", "error");
                break;
            case "quit":
                Quit();
                break;
        }
    }

    private void ApplySettings(JsonElement m)
    {
        int Int(string name, int fallback) => m.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetInt32() : fallback;
        bool Bool(string name, bool fallback) => m.TryGetProperty(name, out var p) && (p.ValueKind == JsonValueKind.True || p.ValueKind == JsonValueKind.False) ? p.GetBoolean() : fallback;
        string Str(string name, string fallback) => m.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() ?? fallback : fallback;

        _settings.ReadKey = Int("readKey", _settings.ReadKey);
        _settings.ReadModifiers = Int("readModifiers", _settings.ReadModifiers);
        _settings.ZoneKey = Int("zoneKey", _settings.ZoneKey);
        _settings.ZoneModifiers = Int("zoneModifiers", _settings.ZoneModifiers);
        _settings.RefineryKey = Int("refineryKey", _settings.RefineryKey);
        _settings.ValueKey = Int("valueKey", _settings.ValueKey);
        _settings.ValueModifiers = Int("valueModifiers", _settings.ValueModifiers);
        _settings.ValueZoneKey = Int("valueZoneKey", _settings.ValueZoneKey);
        _settings.ValueZoneModifiers = Int("valueZoneModifiers", _settings.ValueZoneModifiers);
        _settings.ValueAuto = Bool("valueAuto", _settings.ValueAuto);
        _settings.SosKey = Int("sosKey", _settings.SosKey);
        _settings.SosModifiers = Int("sosModifiers", _settings.SosModifiers);
        _settings.CibleKey = Int("cibleKey", _settings.CibleKey);
        _settings.CibleModifiers = Int("cibleModifiers", _settings.CibleModifiers);
        _settings.SoinsKey = Int("soinsKey", _settings.SoinsKey);
        _settings.SoinsModifiers = Int("soinsModifiers", _settings.SoinsModifiers);
        _settings.TransportKey = Int("transportKey", _settings.TransportKey);
        _settings.TransportModifiers = Int("transportModifiers", _settings.TransportModifiers);
        _settings.ReadyYesKey = Int("readyYesKey", _settings.ReadyYesKey);
        _settings.ReadyYesModifiers = Int("readyYesModifiers", _settings.ReadyYesModifiers);
        _settings.ReadyNoKey = Int("readyNoKey", _settings.ReadyNoKey);
        _settings.ReadyNoModifiers = Int("readyNoModifiers", _settings.ReadyNoModifiers);
        // Boutons de manette : { joy: { read: { id, label } | null, … } }
        if (m.TryGetProperty("joy", out var joyEl) && joyEl.ValueKind == JsonValueKind.Object)
            foreach (var (name, _) in Actions)
            {
                if (!joyEl.TryGetProperty(name, out var jb)) continue;
                if (jb.ValueKind == JsonValueKind.Object && jb.TryGetProperty("id", out var jid) && jid.GetString() is string idStr && idStr.Length > 0)
                    _settings.Joy[name] = new JoyBinding { Id = idStr, Label = jb.TryGetProperty("label", out var jl) ? jl.GetString() ?? idStr : idStr };
                else _settings.Joy.Remove(name);
            }
        if (m.TryGetProperty("refineMethod", out var rmEl) && rmEl.GetString() is string rm && RockValuer.Methods.Any(x => x.Name == rm))
            _settings.RefineMethod = rm;
        _settings.RefineryModifiers = Int("refineryModifiers", _settings.RefineryModifiers);
        _settings.OverlayPosition = Str("overlayPosition", _settings.OverlayPosition);
        _settings.OverlaySeconds = Math.Clamp(Int("overlaySeconds", _settings.OverlaySeconds), 2, 30);
        _settings.RefineryAlerts = Bool("refineryAlerts", _settings.RefineryAlerts);
        _settings.Diagnostic = Bool("diagnostic", _settings.Diagnostic);
        Diagnostic.Enabled = _settings.Diagnostic;
        _settings.StartMinimized = Bool("startMinimized", _settings.StartMinimized);
        _settings.StartWithWindows = Bool("startWithWindows", _settings.StartWithWindows == true);
        _settings.OpenOnGameStart = Bool("openOnGameStart", _settings.OpenOnGameStart);
        _settings.Save();
        Startup.Apply(_settings.StartWithWindows == true);
        var problems = RegisterHotkeys();
        StartLogWatcher();
        PushState();
        if (problems.Count > 0) Toast($"{string.Join(", ", problems)} ne peut pas être surveillé par Windows : relancez le programme ou choisissez une autre touche.", "error");
        else Toast("Réglages enregistrés.", "success");
    }

    private void Toast(string text, string kind) => _window.Post("toast", new { text, kind });

    /* =============================================================== lecture */
    /// <summary>Compte à rebours (depuis la fenêtre) pour laisser le temps de revenir sur le jeu.</summary>
    private async Task<bool> CountdownAsync(int seconds, string what)
    {
        if (seconds <= 0) return true;
        _window.WindowState = FormWindowState.Minimized;
        for (var i = seconds; i > 0; i--)
        {
            _overlay.ShowMessage($"{what} dans {i}…", new[] { "Affichez le jeu avec la signature visible." }, null, ResultKind.Info, _settings);
            await Task.Delay(1000);
        }
        _overlay.Hide();
        await Task.Delay(150);
        return true;
    }

    private void OnAction(int id, string source)
    {
        Diagnostic.Log($"{source} reçu : " + id switch
        {
            HotkeyWindow.ReadId => "lecture", HotkeyWindow.ZoneId => "ciblage", HotkeyWindow.RefineryId => "raffinage",
            HotkeyWindow.ValueId => "valeur du caillou", HotkeyWindow.ValueZoneId => "ciblage du panneau RESULTS",
            HotkeyWindow.SosId => "SOS", HotkeyWindow.CibleId => "cible repérée", HotkeyWindow.SoinsId => "besoin de soins", HotkeyWindow.TransportId => "besoin de transport",
            HotkeyWindow.ReadyYesId => "appel : prêt", _ => "appel : pas prêt"
        });
        if (id == HotkeyWindow.ReadyYesId) { AnswerCall("pret"); return; }
        if (id == HotkeyWindow.ReadyNoId) { AnswerCall("pas_pret"); return; }
        if (id == HotkeyWindow.SosId) { _ = SendAlertAsync(new() { ["kind"] = "sos" }); return; }
        if (id == HotkeyWindow.CibleId) { _ = SendAlertAsync(new() { ["kind"] = "cible" }); return; }
        if (id == HotkeyWindow.SoinsId) { _ = SendAlertAsync(new() { ["kind"] = "soins" }); return; }
        if (id == HotkeyWindow.TransportId) { _ = SendAlertAsync(new() { ["kind"] = "transport" }); return; }
        if (id == HotkeyWindow.ReadId) _ = ReadAsync(0);
        else if (id == HotkeyWindow.ZoneId) _ = TargetZoneAsync(0);
        else if (id == HotkeyWindow.RefineryId) _ = ReadRefineryScreenAsync();
        else if (id == HotkeyWindow.ValueId) _ = ReadValueAsync(manual: true);
        else if (id == HotkeyWindow.ValueZoneId) _ = TargetResultsAsync(0);
    }

    /// <summary>Lecture et ciblage réservés aux membres connectés.</summary>
    private bool RequireAuth()
    {
        if (AuthService.SignedIn) return true;
        Diagnostic.Log("Refusé : pas connecté avec Discord");
        _overlay.ShowMessage("Connexion requise", new[] { "Ouvrez Parallax Signature et connectez-vous avec Discord." }, null, ResultKind.Warn, _settings);
        _window.ShowAndFocus();
        return false;
    }

    private async Task ReadAsync(int countdown)
    {
        if (_busy) { Diagnostic.Log("Ignoré : une lecture est déjà en cours"); return; }
        if (!RequireAuth()) return;
        if (_settings.Zones.Count == 0)
        {
            Diagnostic.Log("Refusé : aucune zone ciblée");
            _overlay.ShowMessage("Zone non ciblée",
                new[] { $"Appuyez d’abord sur {Settings.KeyLabel(_settings.ZoneKey, _settings.ZoneModifiers)} en jeu pour indiquer où se trouve le nombre." },
                null, ResultKind.Warn, _settings);
            Toast("Ciblez d’abord la zone du nombre.", "error");
            return;
        }
        _busy = true;
        try
        {
            await CountdownAsync(countdown, "Lecture");
            _overlay.ShowWorking("Analyse de la signature", "Lecture d’écran en cours", _settings);
            var screen = GameScreen.Bounds();
            // Chaque cockpit affiche la signature à un endroit différent : on essaie d'abord la zone
            // du vaisseau actuel (d'après le journal du jeu), puis les autres zones enregistrées.
            var ship = CurrentShip();
            var order = _settings.Zones
                .OrderByDescending(z => z.Verified)            // zones vérifiées d'abord
                .ThenByDescending(z => ship != null && z.Ship == ship)
                .ThenByDescending(z => z.LastUsed)
                .ToList();
            Diagnostic.Log($"Lecture · {GameScreen.Describe()} · vaisseau d'après le journal : {ship ?? "inconnu"} · {order.Count} zone(s)");
            Diagnostic.SaveScreen(screen, order.Select(z => (z.Zone.ToScreen(screen), z.Ship == "" ? "zone" : z.Ship)));
            ReadResult? fallback = null;
            ShipZone? fallbackZone = null;
            ReadResult? found = null;
            foreach (var z in order)
            {
                var rect = z.Zone.ToScreen(screen);
                var r = await Task.Run(() => Reader.ReadScreenAsync(rect, _settings.Diagnostic, Plausible));
                // Rien lu : la zone est peut-être trop serrée. On réessaie avec une zone élargie autour.
                if (r.Value == null)
                {
                    var wide = Rectangle.Intersect(screen, Rectangle.Inflate(rect, Math.Max(rect.Width * 3 / 5, 60), Math.Max(rect.Height * 2 / 5, 16)));
                    var r2 = await Task.Run(() => Reader.ReadScreenAsync(wide, _settings.Diagnostic, Plausible));
                    Diagnostic.Log($"  zone élargie {wide.Width}x{wide.Height} en ({wide.X},{wide.Y}) → {(r2.Value?.ToString() ?? "rien lu")} · lectures : {r2.Detail}");
                    if (r2.Value != null) { r.Preview?.Dispose(); r = r2; }
                    else r2.Preview?.Dispose();
                }
                // Toujours rien : le cadre orange de la signature a pu bouger avec la tête ou le vaisseau
                if (r.Value == null)
                {
                    var (r3, badge) = await Task.Run(() => Reader.ReadBadgeAroundAsync(rect, screen, Plausible));
                    Diagnostic.Log(badge is Rectangle bb
                        ? $"  cadre orange trouvé {bb.Width}x{bb.Height} en ({bb.X},{bb.Y}) → {(r3?.Value?.ToString() ?? "rien lu")} · lectures : {r3?.Detail}"
                        : "  aucun cadre orange autour de la zone");
                    if (r3?.Value != null) { r.Preview?.Dispose(); r = r3; }
                    else r3?.Preview?.Dispose();
                }
                Diagnostic.Log($"  zone « {(z.Ship == "" ? "sans vaisseau" : z.Ship)} » {rect.Width}x{rect.Height} en ({rect.X},{rect.Y}) ciblée sur un écran {z.Zone.ScreenWidth}x{z.Zone.ScreenHeight} → "
                    + (r.Value is int lu ? $"{lu} ({r.Votes}/{r.Tries} lectures, {(Plausible(lu) ? "minerai connu" : "aucun minerai")})" : $"rien lu ({r.Tries} essais)")
                    + (r.Raw is int brut ? $" · corrigé depuis {brut}" : "")
                    + (r.Alternatives is { Length: > 0 } alt ? $" · ou {string.Join(" / ", alt)}" : "")
                    + $" · lectures : {r.Detail}");
                if (r.Value is int v && Plausible(v))
                {
                    found = r;
                    z.LastUsed = DateTime.UtcNow;
                    if (z.Ship == "" && ship != null && !_settings.Zones.Any(x => x.Ship == ship)) z.Ship = ship;
                    _settings.Save();
                    break;
                }
                if (r.Value != null && fallback == null) { fallback = r; fallbackZone = z; }
                else r.Preview?.Dispose();
            }
            if (found != null) { fallback?.Preview?.Dispose(); Publish(found, null); }
            else if (fallback != null) Publish(fallback, null);
            else
            {
                Publish(new ReadResult(null, 0, 0, null), null);
                if (ship != null && !_settings.Zones.Any(z => z.Ship == ship))
                    Toast($"Pas de zone pour le {ship} : appuyez sur {Settings.KeyLabel(_settings.ZoneKey, _settings.ZoneModifiers)} avec la signature affichée.", "error");
            }
        }
        catch (Exception ex)
        {
            Diagnostic.Log("Erreur de lecture : " + ex);
            _overlay.ShowMessage("Lecture impossible", new[] { ex.Message }, null, ResultKind.Warn, _settings);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Part commune de deux rectangles (0 à 1, par rapport au plus petit).</summary>
    private static double Overlap(Rectangle a, Rectangle b)
    {
        var i = Rectangle.Intersect(a, b);
        if (i.IsEmpty) return 0;
        var small = Math.Min(a.Width * a.Height, b.Width * b.Height);
        return small <= 0 ? 0 : i.Width * i.Height / (double)small;
    }

    /// <summary>Le nombre correspond-il à un minerai connu (vaisseau, véhicule ou à pied) ?</summary>
    private static bool Plausible(int value) => Decoder.Decode(value, SignatureData.Current, "").Plausible;

    private void Publish(ReadResult result, string? prefix)
    {
        var view = Presenter.Describe(result.Value, result.Votes, result.Tries, _settings.StarSystem, "jeu", prefix, result.Raw, result.Alternatives);
        if (view.Value != null && view.Note == null && TelemetryShip() is { } tf)
            view = view with { Note = $"Vaisseau : {(string.IsNullOrWhiteSpace(tf.ShipName) ? tf.ShipKey : tf.ShipName)} (reconnu par la télémétrie du jeu)" };
        string? preview = null;
        if (result.Preview != null)
        {
            using var ms = new MemoryStream();
            result.Preview.Save(ms, ImageFormat.Png);
            preview = "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
            result.Preview.Dispose();
        }
        // Image de la ressource : tout de suite si elle est déjà téléchargée, sinon dès qu'elle arrive
        var imageUrl = view.OreName != null ? _prices?.ImageFor(view.OreName) : null;
        _overlay.ShowResult(view, _settings, ImageCache.TryGet(imageUrl));
        if (imageUrl != null && ImageCache.TryGet(imageUrl) == null)
        {
            var shown = view;
            _ = ImageCache.GetAsync(imageUrl).ContinueWith(t =>
            {
                if (t.Result == null) return;
                try { _window.BeginInvoke(new Action(() => { if (_overlay.Visible && ReferenceEquals(_lastShown, shown)) _overlay.ShowResult(shown, _settings, t.Result); })); }
                catch { /* fenêtre fermée */ }
            });
        }
        _lastShown = view;
        if (_prices == null) _ = PricesAsync();
        if (view.Value != null) History.Add(view);
        _window.Post("result", new { view, preview, store = true, image = imageUrl });
        PushState();
    }

    private async Task TargetZoneAsync(int countdown)
    {
        if (_busy || !RequireAuth()) return;
        _busy = true;
        try
        {
            await CountdownAsync(countdown, "Capture de l’écran");
            var screen = GameScreen.Bounds();
            using var frame = Reader.Capture(screen);   // image figée, en mémoire seulement
            Rectangle? selected;
            using (var selector = new ZoneSelectorForm(frame, screen))
            {
                selector.ShowDialog();
                selected = selector.Selected;
            }
            if (selected is not { } r) { Diagnostic.Log("Ciblage annulé"); return; }
            Diagnostic.Log($"Ciblage · {GameScreen.Describe()} · vaisseau : {CurrentShip() ?? "inconnu"} · rectangle {r.Width}x{r.Height} en ({r.X},{r.Y})");
            using (var sel = frame.Clone(r, frame.PixelFormat)) Diagnostic.Save(sel);
            var zone = new ZoneRect { X = r.X, Y = r.Y, Width = r.Width, Height = r.Height, ScreenWidth = screen.Width, ScreenHeight = screen.Height };
            var ship = CurrentShip() ?? "";
            // On lit d'abord : une zone sans nombre n'est pas enregistrée (elle remplacerait une bonne zone)
            using var crop = frame.Clone(r, frame.PixelFormat);
            var result = await Reader.ReadImagesAsync(new[] { crop }, Plausible);
            Diagnostic.Log("  lecture de la zone ciblée → " + (result.Value?.ToString() ?? "rien lu") + $" · lectures : {result.Detail}");
            // Rien sur l'image figée : on relit l'écran en direct quelques fois (le nombre a pu clignoter)
            for (var i = 0; i < 3 && result.Value == null; i++)
            {
                result.Preview?.Dispose();
                await Task.Delay(250);
                result = await Reader.ReadScreenAsync(zone.ToScreen(screen), _settings.Diagnostic, Plausible);
                Diagnostic.Log($"  relecture en direct {i + 1} → " + (result.Value?.ToString() ?? "rien lu") + $" · lectures : {result.Detail}");
            }
            var verified = result.Value != null;
            // Rectangle tracé bien plus grand que le nombre : on le resserre autour du nombre (icône comprise)
            // Désactivé : resserrer la zone faisait rater les nombres plus longs ou décalés
            if (false && verified && result.Value is int found)
            {
                var spot = await Reader.LocateNumberAsync(crop, found);
                if (spot == null)
                {
                    using var again = Reader.Capture(zone.ToScreen(screen));
                    spot = await Reader.LocateNumberAsync(again, found);
                }
                if (spot is Rectangle n && n.Width * n.Height * 6 < r.Width * r.Height)
                {
                    // Large à gauche et à droite : un nombre plus long (45,000 au lieu de 7,170)
                    // ou décalé doit encore tenir dedans ; serré en hauteur seulement
                    var h = n.Height;
                    var cx = n.Left + n.Width / 2;
                    var half = Math.Max(n.Width / 2 + h * 4, h * 7);
                    var tight = Rectangle.FromLTRB(
                        Math.Max(0, cx - half), Math.Max(0, n.Top - h),
                        Math.Min(r.Width, cx + half), Math.Min(r.Height, n.Bottom + h));
                    var abs = new Rectangle(r.X + tight.X, r.Y + tight.Y, tight.Width, tight.Height);
                    Diagnostic.Log($"  zone resserrée autour du nombre : {abs.Width}x{abs.Height} en ({abs.X},{abs.Y})");
                    zone = new ZoneRect { X = abs.X, Y = abs.Y, Width = abs.Width, Height = abs.Height, ScreenWidth = screen.Width, ScreenHeight = screen.Height };
                    r = abs;
                }
            }
            // Zone vérifiée : remplace la zone du même vaisseau et celles au même endroit.
            // Zone non vérifiée : ajoutée sans rien effacer (les bonnes zones restent).
            if (verified)
                _settings.Zones.RemoveAll(z => (ship != "" && z.Ship == ship) || Overlap(z.Zone.ToScreen(screen), r) > 0.4);
            else
                _settings.Zones.RemoveAll(z => Overlap(z.Zone.ToScreen(screen), r) > 0.9);
            _settings.Zones.Add(new ShipZone { Ship = ship, Zone = zone, LastUsed = DateTime.UtcNow, Verified = verified });
            while (_settings.Zones.Count > Settings.MaxZones)
                _settings.Zones.Remove(_settings.Zones.OrderBy(z => z.LastUsed).First());
            _settings.Save();
            if (r.Width * r.Height > 250_000)
                Toast("Zone enregistrée, mais très grande : un rectangle serré autour du nombre se lit mieux et plus vite.", "error");
            if (verified) { Publish(result, "Zone enregistrée"); return; }
            result.Preview?.Dispose();
            PushState();
            _overlay.ShowMessage("Zone ajoutée, nombre non lu",
                new[] { "Le programme n’a pas réussi à lire de nombre dans ce rectangle.", "Essayez votre touche de lecture sur une signature.", "Si rien ne marche : mode diagnostic, puis envoyez le .zip." },
                null, ResultKind.Warn, _settings);
        }
        catch (Exception ex)
        {
            Diagnostic.Log("Erreur de ciblage : " + ex);
            _overlay.ShowMessage("Ciblage impossible", new[] { ex.Message }, null, ResultKind.Warn, _settings);
        }
        finally
        {
            _busy = false;
        }
    }

    /* ============================================ valeur du caillou (panneau RESULTS) */
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    private async Task<PriceBook?> PricesAsync()
    {
        if (_prices != null && DateTime.UtcNow - _prices.LoadedAt < TimeSpan.FromHours(1)) return _prices;
        try { _prices = await PriceBook.LoadAsync(); _prices.Preload(); Diagnostic.Log("Prix et images chargés"); }
        catch (Exception ex) { Diagnostic.Log("Prix indisponibles : " + ex.Message); }
        return _prices;
    }

    private IEnumerable<ShipZone> ResultZonesInOrder()
    {
        var ship = CurrentShip();
        return _settings.ResultZones
            .OrderByDescending(z => ship != null && z.Ship == ship)
            .ThenByDescending(z => z.LastUsed);
    }

    /// <summary>Lecture automatique : toutes les 1,5 s, seulement quand le jeu est au premier plan.</summary>
    private DateTime _nextPriceTry;
    private RockReading? _valueReading;
    private DateTime _valueShownAt;

    /// <summary>Masse, résistance et instabilité lues sur le scanner → page « Cassable ? » du programme.</summary>
    private void PostRock(RockReading r)
    {
        if (r.Mass is null && r.Resistance is null) return;
        _window.Post("rock", new { mass = r.Mass, res = r.Resistance, inst = r.Instability });
    }

    private async Task AutoValueTickAsync()
    {
        // Prix et images chargés dès la connexion (puis toutes les heures)
        if (AuthService.SignedIn && _prices == null && DateTime.UtcNow > _nextPriceTry)
        {
            _nextPriceTry = DateTime.UtcNow.AddMinutes(5);
            _ = PricesAsync();
        }
        if (_busy || _valueBusy || !_settings.ValueAuto || _settings.ResultZones.Count == 0 || !AuthService.SignedIn || !Reader.Available) return;
        // Télémétrie du jeu : assis à un poste autre que le minage, le panneau RESULTS n'existe pas, on ne le cherche pas.
        // (À pied, sans télémétrie ou mode inconnu : lecture comme avant.)
        if (!MiningPanelPossible())
        {
            if (_valuePanel.Visible && !_valuePanel.ShowingManual) _valuePanel.Hide();
            return;
        }
        var game = GameScreen.GameWindow();
        if (game == IntPtr.Zero || GetForegroundWindow() != game)
        {
            if (_valuePanel.Visible && !_valuePanel.ShowingManual) _valuePanel.Hide();
            return;
        }
        _valueBusy = true;
        try
        {
            var screen = GameScreen.Bounds();
            var zone = ResultZonesInOrder().First();
            var rect = zone.Zone.ToScreen(screen);
            // Image inchangée depuis la dernière lecture (moins de 10 s) : rien à refaire
            var skip = DateTime.UtcNow - _valueLastOcr < TimeSpan.FromSeconds(10) ? _valueHash : 0;
            // Lecture complète (5 images) même en automatique : un caillou sur fond clair est souvent mal lu en lecture rapide
            var (texts, hash) = await Reader.ReadPanelAsync(rect, quick: false, skip, saveDiagnostic: false);
            if (texts == null) { _valuePanel.KeepAlive(); return; }   // image inchangée : le caillou est toujours là
            _valueHash = hash;
            _valueLastOcr = DateTime.UtcNow;
            // « NO DATA » : plus de caillou sous le scanner, la valeur s'en va au bout d'environ 3 s
            if (RockParser.IsNoData(texts))
            {
                if (++_valueMisses >= 2 && _valuePanel.Visible && !_valuePanel.ShowingManual) _valuePanel.Hide();
                return;
            }
            var reading = RockParser.Parse(texts, SignatureData.Current.Select(o => o.Name));
            if (reading != null) PostRock(reading);
            // Mode diagnostic : lecture incomplète (total loin de 100 %) notée avec le texte lu, pour corriger la lecture
            if (Diagnostic.Enabled && (reading == null || reading.Materials.Sum(x => x.Percent) < 98))
                Diagnostic.Log($"Lecture auto RESULTS incomplète → {(reading == null ? "rien" : string.Join(", ", reading.Materials.Select(x => $"{x.Name} {x.Percent:0.##}%")))} · texte : "
                    + string.Join(" | ", texts.Select(t => t.Replace("\n", " / "))));
            if (reading == null || reading.Scu is null)
            {
                // Panneau toujours à l'écran mais mal lu cette fois (scintillement, « LOCK · TARG · AUTO » par-dessus…) :
                // on garde la valeur affichée. On ne la retire que si le panneau a disparu depuis environ 6 s.
                var panelThere = texts.Any(t => System.Text.RegularExpressions.Regex.IsMatch(t ?? "", @"RESULT|C[O0][MN]P|CARGO|MASS|INST",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase));
                if (panelThere) { _valueMisses = 0; _valuePanel.KeepAlive(); return; }
                if (++_valueMisses >= 4 && _valuePanel.Visible && !_valuePanel.ShowingManual
                    && DateTime.UtcNow - _valueShownAt > TimeSpan.FromSeconds(8)) _valuePanel.Hide();
                return;
            }
            _valueMisses = 0;
            // Même caillou relu moins bien (moins de minerais trouvés) : on garde la meilleure lecture affichée
            if (_valuePanel.Visible && _valueReading is { } last && last.Scu == reading.Scu && last.Mass == reading.Mass
                && reading.Materials.Count < last.Materials.Count) { _valuePanel.KeepAlive(); return; }
            var prices = await PricesAsync();
            if (prices == null) return;
            _valueReading = reading;
            _valueShownAt = DateTime.UtcNow;
            _valuePanel.ShowValue(RockValuer.Value(reading, prices, _settings.RefineMethod), rect, screen, manual: false);
        }
        catch (Exception ex) { Diagnostic.Log("Lecture auto du panneau RESULTS : " + ex.Message); }
        finally { _valueBusy = false; }
    }

    /// <summary>Touche : lecture plus poussée, affichée 15 s.</summary>
    private async Task ReadValueAsync(bool manual)
    {
        if (_valueBusy || !RequireAuth()) return;
        if (_settings.ResultZones.Count == 0)
        {
            _overlay.ShowMessage("Panneau RESULTS non ciblé",
                new[] { $"Scannez un caillou puis appuyez sur {Settings.KeyLabel(_settings.ValueZoneKey, _settings.ValueZoneModifiers)}", "pour entourer le panneau RESULTS." },
                null, ResultKind.Info, _settings);
            return;
        }
        _valueBusy = true;
        try
        {
            _overlay.ShowWorking("Analyse du caillou", "Lecture d’écran en cours", _settings);
            var screen = GameScreen.Bounds();
            foreach (var z in ResultZonesInOrder())
            {
                var rect = z.Zone.ToScreen(screen);
                var (read, _) = await Reader.ReadPanelAsync(rect, quick: false);
                var texts = read ?? new List<string>();
                var reading = RockParser.Parse(texts, SignatureData.Current.Select(o => o.Name));
                if (reading != null) PostRock(reading);
                Diagnostic.Log($"Panneau RESULTS « {(z.Ship == "" ? "sans vaisseau" : z.Ship)} » → "
                    + (reading == null ? "rien lu" : $"{reading.Materials.Count} matériau(x), {reading.Scu:0.###} SCU{(reading.ScuEstimated ? " (estimé)" : "")}")
                    + " · texte : " + string.Join(" | ", texts.Select(t => t.Replace('\n', ' '))));
                if (reading?.Scu is null) continue;
                var prices = await PricesAsync();
                if (prices == null)
                {
                    _overlay.ShowMessage("Prix indisponibles", new[] { "Vérifiez la connexion internet, puis réessayez." }, null, ResultKind.Warn, _settings);
                    return;
                }
                _overlay.Hide();
                z.LastUsed = DateTime.UtcNow;
                _settings.Save();
                _valuePanel.ShowValue(RockValuer.Value(reading, prices, _settings.RefineMethod), rect, screen, manual);
                return;
            }
            _overlay.ShowMessage("Panneau RESULTS illisible",
                new[] { "Scannez un caillou pour afficher le panneau,", $"ou ciblez-le à nouveau avec {Settings.KeyLabel(_settings.ValueZoneKey, _settings.ValueZoneModifiers)}." },
                null, ResultKind.Warn, _settings);
        }
        catch (Exception ex)
        {
            Diagnostic.Log("Erreur valeur du caillou : " + ex);
            _overlay.ShowMessage("Lecture impossible", new[] { ex.Message }, null, ResultKind.Warn, _settings);
        }
        finally { _valueBusy = false; }
    }

    /// <summary>Entourer le panneau RESULTS (une fois par vaisseau).</summary>
    private async Task TargetResultsAsync(int countdown)
    {
        if (_busy || _valueBusy || !RequireAuth()) return;
        _busy = true;
        try
        {
            await CountdownAsync(countdown, "Capture de l’écran");
            _valuePanel.Hide();
            var screen = GameScreen.Bounds();
            using var frame = Reader.Capture(screen);
            Rectangle? selected;
            using (var selector = new ZoneSelectorForm(frame, screen))
            {
                selector.ShowDialog();
                selected = selector.Selected;
            }
            if (selected is not { } r) return;
            var zone = new ZoneRect { X = r.X, Y = r.Y, Width = r.Width, Height = r.Height, ScreenWidth = screen.Width, ScreenHeight = screen.Height };
            var ship = CurrentShip() ?? "";
            _settings.ResultZones.RemoveAll(z => (ship != "" && z.Ship == ship) || Overlap(z.Zone.ToScreen(screen), r) > 0.4);
            _settings.ResultZones.Add(new ShipZone { Ship = ship, Zone = zone, LastUsed = DateTime.UtcNow });
            while (_settings.ResultZones.Count > Settings.MaxZones)
                _settings.ResultZones.Remove(_settings.ResultZones.OrderBy(z => z.LastUsed).First());
            _settings.Save();
            PushState();
            Diagnostic.Log($"Panneau RESULTS ciblé · vaisseau : {(ship == "" ? "inconnu" : ship)} · {r.Width}x{r.Height} en ({r.X},{r.Y})");
            _busy = false;
            await ReadValueAsync(manual: true);
        }
        catch (Exception ex)
        {
            _overlay.ShowMessage("Ciblage impossible", new[] { ex.Message }, null, ResultKind.Warn, _settings);
        }
        finally { _busy = false; }
    }

    /* ============================================ raffinage relié au site */
    /// <summary>Touche en jeu : lit l'écran de l'ordre de raffinage et ouvre le formulaire.</summary>
    private async Task ReadRefineryScreenAsync(int countdown = 0)
    {
        if (_readingRefinery || !RequireAuth()) return;
        _readingRefinery = true;
        try
        {
            await CountdownAsync(countdown, "Lecture de l’écran de raffinage");
            _overlay.ShowWorking("Analyse de l’ordre de raffinage", "Gardez l’écran de l’ordre affiché un instant", _settings);
            var screen = GameScreen.Bounds();
            var texts = await Reader.ReadScreenTextsAsync(screen);
            await EnsureRefineryDataAsync();
            var splits = await MySplitsAsync();
            _overlay.ShowMessage("Écran de raffinage lu", new[] { "Vérifiez et choisissez la sortie dans Parallax Signature." }, null, ResultKind.Good, _settings);
            _window.ShowAndFocus("raffinage");
            _window.Post("refineryCapture", new { texts, splits, terminals = _terminals, commodities = _commodities });
        }
        catch (Exception ex)
        {
            _overlay.ShowMessage("Lecture impossible", new[] { ex.Message }, null, ResultKind.Warn, _settings);
        }
        finally
        {
            _readingRefinery = false;
        }
    }

    private async Task EnsureRefineryDataAsync()
    {
        if (_commodities != null && _terminals != null) return;
        using (var c = await SiteApi.GetAsync("sc_commodities?select=id,name,is_raw&order=name"))
        {
            _commodities = c.RootElement.EnumerateArray()
                .Where(x => (x.TryGetProperty("is_raw", out var r) && r.ValueKind == JsonValueKind.True)
                            || System.Text.RegularExpressions.Regex.IsMatch(x.GetProperty("name").GetString() ?? "", @"\((raw|ore)\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                .Select(x => (object)new { id = x.GetProperty("id").GetInt32(), name = x.GetProperty("name").GetString() })
                .ToList();
        }
        using (var t = await SiteApi.GetAsync("sc_refinery_yields?select=terminal_name&limit=5000"))
        {
            _terminals = t.RootElement.EnumerateArray()
                .Select(x => x.TryGetProperty("terminal_name", out var n) ? n.GetString() : null)
                .Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n!).Distinct().OrderBy(n => n).ToList();
        }
    }

    private static async Task<List<object>> MySplitsAsync()
    {
        using var doc = await SiteApi.RpcAsync("refinery_my_splits", new { });
        return doc.RootElement.EnumerateArray().Select(x => (object)new
        {
            id = x.GetProperty("id").GetString(),
            name = x.GetProperty("name").GetString(),
            occurredOn = x.TryGetProperty("occurred_on", out var d) ? d.GetString() : null,
            gainAvailableAt = x.TryGetProperty("gain_available_at", out var g) && g.ValueKind == JsonValueKind.String ? g.GetString() : null,
            orders = x.TryGetProperty("orders", out var o) && o.ValueKind == JsonValueKind.Number ? o.GetInt32() : 0
        }).ToList();
    }

    private async Task SaveRefineryOrderAsync(JsonElement m)
    {
        string? S(string n) => m.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        double? D(string n) => m.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
        try
        {
            var duration = (int)Math.Round(D("duration") ?? 0);
            using var doc = await SiteApi.RpcAsync("refinery_order_add", new
            {
                p_split = S("splitId"),
                p_station = S("station"),
                p_method = S("method"),
                p_material = S("material"),
                p_raw_scu = D("rawScu"),
                p_yield = D("yieldPct"),
                p_cost = D("cost") is { } c ? (long?)Math.Round(c) : null,
                p_duration = duration
            });
            var end = DateTime.Now.AddMinutes(duration);
            _window.Post("refinerySaved", new { ok = true });
            Toast($"Ordre enregistré sur la sortie : fin prévue {(end.Date == DateTime.Today ? "à" : "le " + end.ToString("dd/MM") + " à")} {end:HH:mm}.", "success");
        }
        catch (Exception ex)
        {
            _window.Post("refinerySaved", new { ok = false });
            Toast(ex is SiteException ? ex.Message : "Enregistrement impossible : " + ex.Message, "error");
        }
    }

    /// <summary>Le jeu annonce la fin d'un raffinage : on retrouve la sortie concernée.</summary>
    private int _personalTick;
    private bool _personalBusy;

    /// <summary>
    /// Raffinages perso (page « Mes raffinages » du site) : prévient quand l'heure de fin est passée,
    /// même si le site est fermé. Chaque raffinage n'est signalé qu'une fois.
    /// </summary>
    private async Task PersonalRefineriesTickAsync()
    {
        if (_personalBusy || !AuthService.SignedIn || AuthService.Profile == null) return;
        _personalBusy = true;
        try
        {
            var now = DateTime.UtcNow;
            var since = now.AddHours(-12).ToString("yyyy-MM-ddTHH:mm:ssZ");
            var until = now.ToString("yyyy-MM-ddTHH:mm:ssZ");
            using var doc = await SiteApi.GetAsync($"personal_refineries?select=id,name,station,refined_scu,material&profile_id=eq.{AuthService.Profile.Id}&collected_at=is.null&hidden=is.false&expected_at=gte.{since}&expected_at=lte.{until}&order=expected_at");
            var fresh = doc.RootElement.EnumerateArray()
                .Where(r => r.GetProperty("id").GetString() is string id && !_settings.NotifiedPersonalRefineries.Contains(id)).ToList();
            if (fresh.Count == 0) return;
            foreach (var r in fresh)
            {
                string? Str(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                var station = System.Text.RegularExpressions.Regex.Replace(Str("station") ?? "", @"^Refinement Processing\s*-\s*", "");
                var qty = r.TryGetProperty("refined_scu", out var q) && q.ValueKind == JsonValueKind.Number ? $"{q.GetDouble().ToString("0.##", CultureInfo.GetCultureInfo("fr-FR"))} SCU" : null;
                var message = string.Join(" · ", new[] { $"« {Str("name")} » est prêt", station, qty }.Where(x => !string.IsNullOrWhiteSpace(x)));
                _refinery.Insert(0, new RefineryEntry(message, DateTime.Now));
                _settings.NotifiedPersonalRefineries.Add(r.GetProperty("id").GetString()!);
                if (_settings.RefineryAlerts)
                {
                    _tray.ShowBalloonTip(8000, "Raffinage perso terminé", message + ". Récupérez-le sur le site, page Mes raffinages.", ToolTipIcon.Info);
                    _overlay.ShowMessage("Raffinage perso terminé", new[] { message }, null, ResultKind.Info, _settings);
                }
            }
            if (_settings.NotifiedPersonalRefineries.Count > 300)
                _settings.NotifiedPersonalRefineries = _settings.NotifiedPersonalRefineries.TakeLast(300).ToList();
            _settings.Save();
            PushState();
        }
        catch (Exception ex) { Diagnostic.Log("Raffinages perso : " + ex.Message); }
        finally { _personalBusy = false; }
    }

    /// <summary>Un raffinage perso en attente à cette station ? (alors la fin lue dans le journal ne concerne pas forcément une sortie)</summary>
    private async Task<bool> HasPersonalRefineryAsync(string station)
    {
        if (AuthService.Profile == null || string.IsNullOrWhiteSpace(station)) return false;
        try
        {
            using var doc = await SiteApi.GetAsync($"personal_refineries?select=id&profile_id=eq.{AuthService.Profile.Id}&collected_at=is.null&station=ilike.*{Uri.EscapeDataString(station)}*&limit=1");
            return doc.RootElement.GetArrayLength() > 0;
        }
        catch { return false; }
    }

    private async Task OnRefineryCompletedAsync(string message, string station)
    {
        var key = System.Text.RegularExpressions.Regex.Match(station, @"[A-Z]{3}-L\d").Value;
        if (key.Length == 0) key = System.Text.RegularExpressions.Regex.Replace(station, @"\s*Station$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        var entry = new RefineryEntry(message, DateTime.Now);
        _refinery.Insert(0, entry);
        if (_settings.RefineryAlerts)
        {
            _tray.ShowBalloonTip(8000, "Raffinage terminé", message, ToolTipIcon.Info);
            _overlay.ShowMessage("Raffinage terminé", new[] { message }, null, ResultKind.Info, _settings);
        }
        PushState();
        if (!AuthService.SignedIn) return;
        try
        {
            using var doc = await SiteApi.RpcAsync("refinery_candidates", new { p_station = key });
            var candidates = doc.RootElement.EnumerateArray()
                .GroupBy(x => x.GetProperty("split_id").GetString())
                .Select(g => g.First())
                .Select(x => new
                {
                    splitId = x.GetProperty("split_id").GetString(),
                    name = x.GetProperty("split_name").GetString(),
                    expectedAt = x.TryGetProperty("expected_at", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null,
                    material = x.TryGetProperty("material", out var mt) && mt.ValueKind == JsonValueKind.String ? mt.GetString() : null
                }).ToList();
            if (candidates.Count == 1)
            {
                await CompleteRefineryAsync(candidates[0].splitId!, key, candidates[0].name);
                return;
            }
            // Aucune sortie, mais un raffinage perso à cette station : c'est sans doute lui (signalé à part)
            if (candidates.Count == 0 && await HasPersonalRefineryAsync(key))
            {
                _ = PersonalRefineriesTickAsync();
                return;
            }
            // Plusieurs sorties possibles, ou aucune : on demande
            var splits = candidates.Count == 0 ? await MySplitsAsync() : null;
            _window.Post("refineryChoose", new { message, station = key, candidates, splits });
            _tray.ShowBalloonTip(8000, "Raffinage terminé : quelle sortie ?", "Ouvrez Parallax Signature pour choisir la sortie concernée.", ToolTipIcon.Info);
        }
        catch (Exception ex)
        {
            Toast("Le raffinage n’a pas pu être relié au site : " + ex.Message, "error");
        }
    }

    private async Task CompleteRefineryAsync(string splitId, string station, string? name)
    {
        try
        {
            using var doc = await SiteApi.RpcAsync("refinery_complete", new { p_split = splitId, p_station = station });
            var splitName = name ?? (doc.RootElement.ValueKind == JsonValueKind.String ? doc.RootElement.GetString() : null) ?? "la sortie";
            _overlay.ShowMessage("Sortie prête", new[] { $"« {splitName} » : raffinage terminé.", "Les participants sont prévenus sur Discord." }, null, ResultKind.Good, _settings);
            Toast($"« {splitName} » est prête : les participants sont prévenus sur Discord.", "success");
            _window.Post("refineryDone", new { splitId });
        }
        catch (Exception ex)
        {
            Toast(ex is SiteException ? ex.Message : "Impossible de passer la sortie en prête : " + ex.Message, "error");
        }
    }

    /* ============================================================ fun stats */
    private async Task FlushStatsAsync()
    {
        _stats.Save();
        if (_settings.ShareStats != true || !AuthService.SignedIn) return;
        try { await _stats.FlushAsync(); }
        catch { /* hors ligne : nouvel essai dans 5 minutes */ }
    }

    /// <summary>Page « Cassable ? » : têtes, modules et gadgets de minage (base du site) et signatures des minerais.</summary>
    private async Task LoadGearAsync()
    {
        if (!AuthService.SignedIn)
        {
            Toast("Connectez-vous au site pour charger l'équipement de minage.", "error");
            return;
        }
        try
        {
            using var gear = await SiteApi.GetAsync("sc_mining_gear?select=*");
            var sigs = SignatureData.Current.Where(o => o.Type == "ship")
                .Select(o => new { resource_name = o.Name, signature = o.Signature }).ToList();
            _window.Post("gear", new { gear = gear.RootElement.Clone(), sigs });
        }
        catch (Exception ex)
        {
            Toast("Équipement de minage indisponible : " + ex.Message, "error");
        }
    }

    /// <summary>Page « Cassable ? » : lire, enregistrer et supprimer ses loadouts de minage (base du site).</summary>
    private async Task CassableApiAsync(JsonElement m)
    {
        var id = m.TryGetProperty("id", out var i) && i.TryGetInt32(out var n) ? n : 0;
        var op = m.TryGetProperty("op", out var o) ? o.GetString() : null;
        var args = m.TryGetProperty("args", out var a) ? a.Clone() : default; // le message est libéré après le premier await
        try
        {
            if (!AuthService.SignedIn || AuthService.Profile == null) throw new SiteException("connectez-vous au site");
            object? data = null;
            switch (op)
            {
                case "list":
                    using (var doc = await SiteApi.GetAsync($"mining_loadouts?select=*&profile_id=eq.{AuthService.Profile.Id}&order=created_at"))
                        data = doc.RootElement.Clone();
                    break;
                case "save":
                    using (var doc = await SiteApi.RpcAsync("mining_loadout_save", new
                    {
                        p_id = args.TryGetProperty("id", out var lid) && lid.ValueKind == JsonValueKind.String ? lid.GetString() : null,
                        p_name = args.GetProperty("name").GetString(),
                        p_ship = args.GetProperty("ship").GetString(),
                        p_heads = args.GetProperty("heads"),
                        p_default = args.TryGetProperty("isDefault", out var d) && d.ValueKind == JsonValueKind.True
                    }))
                        data = doc.RootElement.Clone();
                    break;
                case "delete":
                    using (await SiteApi.RpcAsync("mining_loadout_delete", new { p_id = args.GetProperty("id").GetString() })) { }
                    break;
                default:
                    throw new SiteException("action inconnue");
            }
            _window.Post("cassableApi", new { id, ok = true, data });
        }
        catch (Exception ex)
        {
            _window.Post("cassableApi", new { id, ok = false, error = ex.Message });
        }
    }

    private async Task LoadStatsAsync()
    {
        if (!AuthService.SignedIn || AuthService.Profile == null) return;
        try
        {
            await FlushStatsAsync();
            static Dictionary<string, double> Read(JsonDocument d) => d.RootElement.EnumerateArray()
                .ToDictionary(x => x.GetProperty("metric").GetString() ?? "", x => x.GetProperty("total").GetDouble());
            using var all = await SiteApi.RpcAsync("stats_summary", new { p_profile = AuthService.Profile.Id, p_since = (string?)null });
            using var week = await SiteApi.RpcAsync("stats_summary", new { p_profile = AuthService.Profile.Id, p_since = DateTime.Today.AddDays(-6).ToString("yyyy-MM-dd") });
            // Fun stats du site (sessions importées sur le site + envoyées par le programme)
            static JsonElement? Elem(JsonDocument d) => d.RootElement.ValueKind switch
            {
                JsonValueKind.Array => d.RootElement.GetArrayLength() > 0 ? d.RootElement[0].Clone() : null,
                JsonValueKind.Object => d.RootElement.Clone(),
                _ => null
            };
            using var fun = await SiteApi.GetAsync($"profile_fun_stats?select=*&profile_id=eq.{AuthService.Profile.Id}");
            using var funAll = await SiteApi.RpcAsync("fun_stats_period", new { p_profile = AuthService.Profile.Id, p_since = (string?)null });
            using var funWeek = await SiteApi.RpcAsync("fun_stats_period", new { p_profile = AuthService.Profile.Id, p_since = DateTime.Today.AddDays(-6).ToString("yyyy-MM-dd") });
            _window.Post("stats", new { all = Read(all), week = Read(week), funAll = Elem(fun), funWeek = Elem(funWeek), sync = Elem(funAll) });
        }
        catch (Exception ex)
        {
            Toast("Stats indisponibles : " + ex.Message, "error");
        }
    }

    /* ======================================== sessions de jeu → fun stats du site */
    private async Task SessionTickAsync()
    {
        var share = _settings.ShareStats == true;
        await _sessions.TickAsync(share);
        if (!share || !AuthService.SignedIn || _backupBusy || DateTime.UtcNow < _nextBackupSync) return;
        if (LogWatcher.FindGameLog(_settings.GameLogPath) == null) return;   // pas encore de journal : on réessaie à la minute suivante
        _backupBusy = true;
        _nextBackupSync = DateTime.UtcNow.AddMinutes(15);
        try
        {
            var first = _sessions.SentBackups == 0;
            var n = await _sessions.SyncBackupsAsync();
            if (n > 0)
            {
                Diagnostic.Log($"Fun stats : {n} session(s) du dossier logbackups envoyée(s)");
                if (first) Toast($"{n} anciennes sessions de jeu ajoutées à vos fun stats du site.", "success");
                _ = LoadStatsAsync();
            }
        }
        catch (Exception ex) { Diagnostic.Log("Fun stats (logbackups) : " + ex.Message); }
        finally { _backupBusy = false; }
    }

    /// <summary>Bouton « Envoyer mes stats maintenant » : session en cours, anciennes sessions et compteurs, sans attendre.</summary>
    private async Task SyncStatsNowAsync()
    {
        void Done(bool ok) => _window.Post("statsSyncDone", new { ok });
        if (!AuthService.SignedIn) { Toast("Connectez-vous au site pour envoyer vos stats.", "error"); Done(false); return; }
        if (_settings.ShareStats != true) { Toast("Activez « Partager avec la corpo » pour envoyer vos stats.", "error"); Done(false); return; }
        if (!_log.Watching) StartLogWatcher();
        if (LogWatcher.FindGameLog(_settings.GameLogPath) == null)
        {
            Toast("Journal du jeu (Game.log) introuvable. Page Raffinage → « Choisir le fichier… » et sélectionnez Game.log dans le dossier LIVE du jeu.", "error");
            Done(false); PushState(); return;
        }
        if (_backupBusy) { Toast("Envoi déjà en cours, patientez quelques secondes.", "info"); Done(false); return; }
        _backupBusy = true;
        try
        {
            await _sessions.TickAsync(true, force: true);
            var n = await _sessions.SyncBackupsAsync();
            await FlushStatsAsync();
            _nextBackupSync = DateTime.UtcNow.AddMinutes(15);
            Diagnostic.Log($"Fun stats (envoi manuel) : {n} ancienne(s) session(s) envoyée(s)");
            Toast(n > 0 ? $"Stats envoyées : session en cours et {n} ancienne{(n > 1 ? "s" : "")} session{(n > 1 ? "s" : "")} ajoutée{(n > 1 ? "s" : "")}." : "Stats envoyées : tout est à jour sur le site.", "success");
            await LoadStatsAsync();
            Done(true);
        }
        catch (Exception ex)
        {
            Diagnostic.Log("Fun stats (envoi manuel) : " + ex.Message);
            Toast("Envoi impossible : " + ex.Message, "error");
            Done(false);
        }
        finally { _backupBusy = false; }
    }

    /* ============================================================ corpo en direct */
    private async Task PresenceTickAsync(bool force)
    {
        if (_presenceBusy || !_settings.ShareLive || !AuthService.SignedIn) return;
        var f = _settings.TelemetryEnabled ? _telemetry.Latest : null;
        static float? Ratio(float? c, float? m) => c is float cv && m is float mv && mv > 0 ? cv / mv : null;
        var inVehicle = f is { HasVehicle: true };
        var p = new Dictionary<string, object?>
        {
            ["online"] = true,
            ["telemetry"] = f != null,
            ["in_game"] = f is { GameState: 3 },
            ["menu"] = f is { GameState: 1 } || f is { MenuOpen: true },
            ["ship"] = inVehicle ? (string.IsNullOrWhiteSpace(f!.ShipName) ? f.ShipKey : f.ShipName) : null,
            ["location"] = f?.Place,
            ["system"] = f?.StarSystem,
            ["body"] = f?.Body,
            ["ship_class"] = inVehicle ? f!.ShipKey : null,
            ["locomotion"] = f?.Locomotion,
            ["health"] = Ratio(f?.HealthCur, f?.HealthMax),
            ["hunger"] = Ratio(f?.HungerCur, f?.HungerMax),
            ["thirst"] = Ratio(f?.ThirstCur, f?.ThirstMax),
            ["oxygen"] = Ratio(f?.OxygenCur, f?.OxygenMax),
            ["hull"] = inVehicle ? f!.Hull : null,
            ["shield"] = inVehicle ? f!.ShieldLevel : null,
            ["qt_state"] = inVehicle ? QtLabel(f!.QtState) : null,
            ["qt_destination"] = inVehicle && f!.QtState == 4 ? f.QtDestination : null,
            ["equip"] = EquipShare(),
            ["combat"] = CombatShare(f),
            // Toutes les cartes de la télémétrie : chacun choisit lesquelles voir. Le solde seulement si le membre l'a accepté.
            ["share_balance"] = _settings.ShareBalance,
            ["cards"] = f == null ? null : TelemetryCards.Evaluate(f)
                .Where(c => c.Value != null && c.Def.Id != "corpo" && (c.Def.Id != "solde" || _settings.ShareBalance))
                .GroupBy(c => c.Def.Id).Select(g => g.First())
                .ToDictionary(c => c.Def.Id, c => (object)new Dictionary<string, object?>
                {
                    ["l"] = c.Def.Label, ["i"] = c.Def.Icon, ["k"] = c.Def.Cat, ["s"] = c.Def.Section,
                    ["c"] = c.Value!.Color ?? c.Def.Color, ["t"] = c.Value.Text,
                    ["r"] = c.Value.Ratio is float r ? Math.Round(r, 2) : null
                })
        };
        // Blessures (lues dans le journal du jeu, indépendamment de la télémétrie)
        if (_log.Watching)
        {
            var cards = p["cards"] as Dictionary<string, object> ?? new Dictionary<string, object>();
            var (text, color) = InjurySummary();
            cards["blessures"] = new Dictionary<string, object?>
            {
                ["l"] = "Blessures", ["i"] = "heart", ["k"] = "perso", ["s"] = "Santé", ["c"] = color, ["t"] = text, ["r"] = null,
                ["z"] = _log.Injuries.ToDictionary(kv => kv.Key, kv => kv.Value.Tier)
            };
            // Soins portés (journal du jeu) : medpens rangés dans les emplacements de la combinaison, et medgun.
            // Le jeu ne note pas quand un medpen est utilisé : c'est le nombre rangé lors du dernier équipement.
            var eq = _log.Equipment;
            var pens = eq.Count(kv => kv.Key.StartsWith("medPen_attach", StringComparison.OrdinalIgnoreCase)
                || (kv.Key.StartsWith("oxyPen_attach", StringComparison.OrdinalIgnoreCase) && kv.Value.Contains("healing", StringComparison.OrdinalIgnoreCase)));
            cards["medpens"] = new Dictionary<string, object?>
            {
                ["l"] = "Medpens", ["i"] = "heart", ["k"] = "perso", ["s"] = "Soins", ["c"] = pens == 0 ? "r" : pens < 2 ? "o" : "g",
                ["t"] = pens.ToString(), ["r"] = Math.Round(Math.Min(1.0, pens / 4.0), 2)
            };
            var medgun = eq.Values.Any(v => v.Contains("medgun", StringComparison.OrdinalIgnoreCase) && !v.Contains("vial", StringComparison.OrdinalIgnoreCase));
            var vial = eq.Values.Any(v => v.Contains("medgun_vial", StringComparison.OrdinalIgnoreCase));
            cards["medgun"] = new Dictionary<string, object?>
            {
                ["l"] = "Medgun", ["i"] = "heart", ["k"] = "perso", ["s"] = "Soins", ["c"] = medgun ? (vial ? "g" : "o") : "w",
                ["t"] = medgun ? (vial ? "Équipé + fiole" : "Équipé, sans fiole") : "Non", ["r"] = medgun ? 1 : 0
            };
            p["cards"] = cards;
        }
        // Valeurs arrondies : on n'envoie que si quelque chose a vraiment changé
        var key = JsonSerializer.Serialize(p.ToDictionary(kv => kv.Key, kv => kv.Value is float x ? (object)Math.Round(x, 2) : kv.Value));
        var now = DateTime.UtcNow;
        // Tout passe par le relais de la corpo : plus rien n'est envoyé au site (Supabase)
        if (!_relay.Connected) return;
        if (key != _relayLast ? now - _relayAt >= TimeSpan.FromSeconds(1) : now - _relayAt >= TimeSpan.FromSeconds(20))
        {
            _relayLast = key;
            _relayAt = now;
            _ = _relay.SendAsync(new { t = "p", p });
        }
        await Task.CompletedTask;
    }

    private System.Media.SoundPlayer? _helmetPlayer;
    private int _helmetPlayerVol = -1;
    private bool _helmetPlaying;

    /// <summary>Son de l'alerte casque : joué en boucle tant que le bandeau est affiché, coupé dès qu'il disparaît.</summary>
    private void HelmetSound(bool on)
    {
        if (on == _helmetPlaying) return;
        try
        {
            if (on)
            {
                if (_settings.HelmetSoundVolume <= 0) return;   // à 0 % : bandeau seul, sans son
                if (_helmetPlayer == null || _helmetPlayerVol != _settings.HelmetSoundVolume)
                {
                    _helmetPlayer?.Stop();
                    _helmetPlayer?.Dispose();
                    var data = ScaledWav("helmet-alert.wav", _settings.HelmetSoundVolume);
                    if (data == null) return;
                    _helmetPlayer = new System.Media.SoundPlayer(new MemoryStream(data));
                    _helmetPlayer.Load();
                    _helmetPlayerVol = _settings.HelmetSoundVolume;
                }
                _helmetPlayer.PlayLooping();
            }
            else _helmetPlayer?.Stop();
            _helmetPlaying = on;
        }
        catch (Exception ex) { Diagnostic.Log("Son de l'alerte casque : " + ex.Message); _helmetPlaying = on; }
    }

    private void SyncCorpoPanel()
    {
        _telPanel.CorpoMates = _corpoMates;
        _telPanel.CorpoRaid = _settings.CorpoOverlayMode == "raid";
        _telPanel.CorpoRaidColumns = _settings.CorpoRaidColumns;
        _telPanel.CorpoScale = _settings.CorpoTileScale;
    }

    private List<CorpoMate> _corpoMates = new();
    private DateTime _corpoOverlayNext = DateTime.MinValue;

    /// <summary>Membres en jeu pour la carte « Corpo en direct » affichée par-dessus le jeu (sans soi-même).</summary>
    private async Task LoadCorpoOverlayAsync()
    {
        try
        {
            using var doc = await SiteApi.GetAsync("member_presence?select=profile_id,online,in_game,updated_at,ship,location,system,locomotion,health,cards,profiles(pseudo)&online=eq.true&in_game=eq.true&limit=100");
            SetCorpoMates(doc.RootElement);
        }
        catch (Exception ex) { Diagnostic.Log("Corpo en direct (affichage en jeu) : " + ex.Message); }
    }

    /* --------------------------------------------- raid en cours : sorties, opération, équipages en direct */
    private List<System.Text.Json.Nodes.JsonObject> _raidInfos = new();
    private DateTime _raidInfosAt;
    private bool _raidView;   // page « Raid » affichée
    private readonly Dictionary<string, List<System.Text.Json.Nodes.JsonObject>> _raidCrew = new();   // partage « raid seulement », lu sur le relais
    private DateTime _raidCrewAt;

    /// <summary>Sorties en cours (30 min avant à 1 h après la fin) où le membre est inscrit, qu'il dirige, ou toutes s'il est officier.</summary>
    private async Task LoadRaidInfosAsync(bool force)
    {
        if (!AuthService.SignedIn || (!force && DateTime.UtcNow - _raidInfosAt < TimeSpan.FromMinutes(5))) return;
        _raidInfosAt = DateTime.UtcNow;
        var me = AuthService.Profile?.Id;
        try
        {
            var from = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-ddTHH:mm:ssZ");
            var to = DateTime.UtcNow.AddMinutes(30).ToString("yyyy-MM-ddTHH:mm:ssZ");
            using var doc = await SiteApi.GetAsync("raids?select=id,title,mission_type,starts_at,duration_minutes,star_system,meeting_point,leader_id,"
                + "raid_signups(profile_id,status,role,seat_label,ship_name,profiles!raid_signups_profile_id_fkey(pseudo))"
                + $"&status=eq.planned&ended_at=is.null&starts_at=gte.{Uri.EscapeDataString(from)}&starts_at=lte.{Uri.EscapeDataString(to)}&order=starts_at&limit=10");
            var list = new List<System.Text.Json.Nodes.JsonObject>();
            var ops = _relay.Ops();
            foreach (var r in doc.RootElement.EnumerateArray())
            {
                if (System.Text.Json.Nodes.JsonNode.Parse(r.GetRawText()) is not System.Text.Json.Nodes.JsonObject o) continue;
                var id = o["id"]?.GetValue<string>() ?? "";
                var start = DateTime.TryParse(o["starts_at"]?.GetValue<string>(), null, DateTimeStyles.AdjustToUniversal, out var st) ? st : DateTime.UtcNow;
                var mins = o["duration_minutes"]?.GetValue<int?>() ?? 120;
                var running = ops.TryGetValue(id, out var op) && op["ended_at"] == null;
                if (!running && (DateTime.UtcNow < start.AddMinutes(-30) || DateTime.UtcNow > start.AddMinutes(mins + 60))) continue;
                var members = (o["raid_signups"] as System.Text.Json.Nodes.JsonArray ?? new()).OfType<System.Text.Json.Nodes.JsonObject>()
                    .Where(x => x["status"]?.GetValue<string>() is "present" or "maybe").ToList();
                var mine = members.Any(x => x["profile_id"]?.GetValue<string>() == me);
                var leader = o["leader_id"]?.GetValue<string>() == me;
                if (!mine && !leader && !IsOfficer()) continue;
                o["members"] = new System.Text.Json.Nodes.JsonArray(members.Select(x => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
                {
                    ["id"] = x["profile_id"]?.GetValue<string>(),
                    ["pseudo"] = x["profiles"]?["pseudo"]?.GetValue<string>() ?? "Membre",
                    ["status"] = x["status"]?.GetValue<string>(),
                    ["role"] = x["role"]?.GetValue<string>(),
                    ["seat"] = x["seat_label"]?.GetValue<string>(),
                    ["planned_ship"] = x["ship_name"]?.GetValue<string>()
                }).ToArray());
                o.Remove("raid_signups");
                o["can_control"] = leader || IsOfficer();
                o["mine"] = mine;
                list.Add(o);
            }
            _raidInfos = list;
            PostRaid();
            CheckCalls();
        }
        catch (Exception ex) { Diagnostic.Log("Raid en cours : " + ex.Message); }
    }

    /// <summary>Partage « raid seulement » des participants qui ne partagent pas leur état à toute la corpo (toutes les 5 s, page ouverte).</summary>
    private async Task LoadRaidCrewAsync()
    {
        if (!_relay.Connected || DateTime.UtcNow - _raidCrewAt < TimeSpan.FromSeconds(5)) return;
        _raidCrewAt = DateTime.UtcNow;
        foreach (var r in _raidInfos.ToList())
        {
            var id = r["id"]?.GetValue<string>();
            if (id == null) continue;
            _raidCrew[id] = await _relay.GetRaidCrewAsync(id);
        }
    }

    /// <summary>Participants d'une sortie : état reçu du relais (partage corpo, sinon partage raid), avec hologramme du vaisseau.</summary>
    private List<System.Text.Json.Nodes.JsonObject> RaidRows(System.Text.Json.Nodes.JsonObject raid, List<System.Text.Json.Nodes.JsonObject> live)
    {
        var ids = (raid["members"] as System.Text.Json.Nodes.JsonArray ?? new()).OfType<System.Text.Json.Nodes.JsonObject>()
            .Select(x => x["id"]?.GetValue<string>()).Where(x => x != null).ToHashSet();
        var byId = live.Where(r => ids.Contains(r["profile_id"]?.GetValue<string>())).ToDictionary(r => r["profile_id"]!.GetValue<string>(), r => (System.Text.Json.Nodes.JsonObject)r.DeepClone());
        if (_raidCrew.TryGetValue(raid["id"]?.GetValue<string>() ?? "", out var crew))
            foreach (var c in crew)
                if (c["profile_id"]?.GetValue<string>() is { } pid && ids.Contains(pid) && !byId.ContainsKey(pid))
                {
                    var x = (System.Text.Json.Nodes.JsonObject)c.DeepClone();
                    x["online"] = true;
                    x["raid_only"] = true;
                    byId[pid] = x;
                }
        foreach (var r in byId.Values)
        {
            var hid = HoloStore.IdFor(r["ship_class"]?.GetValue<string?>(), r["ship"]?.GetValue<string?>());
            if (hid != null && HoloStore.Ready) r["holo"] = hid;
        }
        return byId.Values.ToList();
    }

    private void PostRaid(List<System.Text.Json.Nodes.JsonObject>? snapshot = null)
    {
        var live = snapshot ?? _relay.Snapshot();
        var ops = _relay.Ops();
        var raids = _raidInfos.Select(r =>
        {
            var o = (System.Text.Json.Nodes.JsonObject)r.DeepClone();
            o["rows"] = new System.Text.Json.Nodes.JsonArray(RaidRows(r, live).Select(x => (System.Text.Json.Nodes.JsonNode)x).ToArray());
            o["op"] = ops.TryGetValue(r["id"]?.GetValue<string>() ?? "", out var op) ? op : null;
            return o;
        }).ToList();
        _window.Post("raid", new { raids, me = AuthService.Profile?.Id, live = _relay.Connected, now = DateTime.UtcNow.ToString("o"), officer = IsOfficer() });
        BuildOperationOverlay(raids);
    }

    /// <summary>Carte « Raid en cours » par-dessus le jeu : l'opération lancée (sinon la première sortie), équipages groupés par vaisseau.</summary>
    private void BuildOperationOverlay(List<System.Text.Json.Nodes.JsonObject> raids)
    {
        var raid = raids.FirstOrDefault(r => r["op"] is System.Text.Json.Nodes.JsonObject o && o["ended_at"] == null) ?? raids.FirstOrDefault(r => r["mine"]?.GetValue<bool>() == true);
        if (raid == null) { _telPanel.Operation = null; TelemetryCards.OperationValue = null; return; }
        string? S(System.Text.Json.Nodes.JsonNode? n, string k) => n?[k] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var x) ? x : null;
        double? D(System.Text.Json.Nodes.JsonNode? n, string k) => n?[k] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<double>(out var x) ? x : null;
        DateTime? T(string? v) => DateTime.TryParse(v, null, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : null;
        var op = raid["op"] as System.Text.Json.Nodes.JsonObject;
        var groups = new Dictionary<string, (string Title, string Status, char Tone, float? Hull, float? Shield, List<CorpoMate> M)>();
        var members = (raid["members"] as System.Text.Json.Nodes.JsonArray ?? new()).OfType<System.Text.Json.Nodes.JsonObject>().ToList();
        var rows = (raid["rows"] as System.Text.Json.Nodes.JsonArray ?? new()).OfType<System.Text.Json.Nodes.JsonObject>()
            .ToDictionary(r => S(r, "profile_id") ?? "", r => r);
        foreach (var m in members.OrderBy(x => S(x, "pseudo")))
        {
            var id = S(m, "id") ?? "";
            rows.TryGetValue(id, out var r);
            var fresh = r != null && T(S(r, "updated_at")) is { } at && DateTime.UtcNow - at < TimeSpan.FromMinutes(2) && r["in_game"]?.GetValue<bool>() == true;
            string key, title, status; char tone; float? hull = null, shield = null;
            if (!fresh) { key = "~off"; title = "Hors jeu"; status = ""; tone = 'm'; }
            else if (S(r, "ship") is { } ship)
            {
                key = "s:" + ship + "|" + S(r, "location");
                title = ship;
                var hits = r!["combat"]?["hits"] as System.Text.Json.Nodes.JsonArray;
                var fire = hits?.OfType<System.Text.Json.Nodes.JsonObject>().Any(h => D(h, "t") is { } ht && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - ht < 12000) == true;
                status = fire ? "sous le feu" : S(r, "qt_state") == "saut" ? "en saut" : "en vol";
                tone = fire ? 'r' : S(r, "qt_state") == "saut" ? 'b' : 'g';
                hull = (float?)D(r, "hull"); shield = (float?)D(r, "shield");
            }
            else { key = "p:" + S(r, "location"); title = "À pied · " + (S(r, "location") ?? "?"); status = ""; tone = 'g'; }
            if (!groups.TryGetValue(key, out var g)) g = (title, status, tone, hull, shield, new List<CorpoMate>());
            if (tone == 'r') g = (g.Title, status, tone, hull ?? g.Hull, shield ?? g.Shield, g.M);
            Dictionary<string, int>? zones = null;
            if (r?["cards"]?["blessures"]?["z"] is System.Text.Json.Nodes.JsonObject z)
                zones = z.Where(kv => kv.Value is System.Text.Json.Nodes.JsonValue).ToDictionary(kv => kv.Key, kv => (int)(D(z, kv.Key) ?? 0));
            g.M.Add(new CorpoMate(id, S(m, "pseudo") ?? "Membre", "", "", fresh ? (float?)D(r, "health") : null, zones));
            groups[key] = g;
        }
        var order = groups.OrderBy(kv => kv.Key == "~off" ? 2 : kv.Value.Tone == 'r' ? 0 : 1).ThenBy(kv => kv.Value.Title)
            .Select(kv => new OperationGroup(kv.Value.Title, kv.Value.Status, kv.Value.Tone, kv.Value.Hull, kv.Value.Shield, kv.Value.M)).ToList();
        // Dernier ordre visant cette sortie, encore récent (10 min)
        var lastOrder = _alertFeed.FirstOrDefault(a => S(a, "kind") == "ordre" && (S(a, "raid_id") == S(raid, "id") || S(a, "raid") == S(raid, "title"))
            && T(S(a, "at")) is { } oat && DateTime.UtcNow - oat < TimeSpan.FromMinutes(10));
        var order_ = lastOrder != null ? $"{S(lastOrder, "title")}{(S(lastOrder, "text") is { Length: > 0 } tx ? " — " + tx : "")}" : null;
        _telPanel.Operation = new OperationView(S(raid, "title") ?? "Sortie", T(S(op, "started_at")), T(S(op, "paused_at")), D(op, "paused_ms") ?? 0,
            op?["ended_at"] != null, S(op, "phase"), order_, order);
        TelemetryCards.OperationValue = new CardValue(S(raid, "title") ?? "Sortie", 1, null);
    }

    /// <summary>Nouvel appel du chef de raid : question par-dessus le jeu (touches) et dans la fenêtre (boutons).</summary>
    private void CheckCalls()
    {
        var me = AuthService.Profile?.Id;
        var ops = _relay.Ops();
        foreach (var raid in _raidInfos.Where(r => r["mine"]?.GetValue<bool>() == true))
        {
            var rid = raid["id"]?.GetValue<string>() ?? "";
            if (!ops.TryGetValue(rid, out var op) || op["call"] is not System.Text.Json.Nodes.JsonObject call) continue;
            var cid = call["id"]?.GetValue<string>();
            if (cid == null || _callsSeen.Contains(cid)) continue;
            _callsSeen.Add(cid);
            if (me != null && call["answers"]?[me] != null) continue;   // déjà répondu (autre poste)
            var at = DateTime.TryParse(call["at"]?.GetValue<string>(), null, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : DateTime.UtcNow;
            if (DateTime.UtcNow - at > TimeSpan.FromMinutes(10)) continue;   // appel ancien (marge pour une horloge de PC décalée)
            var title = raid["title"]?.GetValue<string>() ?? "Sortie";
            var by = call["by"]?.GetValue<string>() ?? "Le chef";
            _pendingCall = (rid, cid, title, by);
            var yes = Settings.KeyLabel(_settings.ReadyYesKey, _settings.ReadyYesModifiers);
            var no = Settings.KeyLabel(_settings.ReadyNoKey, _settings.ReadyNoModifiers);
            if (Binds.GameRunning())
                _alertOverlay.Add(new AlertView("call:" + cid, "appel", $"Appel — êtes-vous prêt ? ({title})", $"{by} demande qui est prêt.", $"Prêt : {yes}   ·   Pas prêt : {no}", false, DateTime.UtcNow, 90));
            _window.Post("callPrompt", new { raid = rid, call = cid, title, by, yes, no });
            PlayCallHorn();
            if (!_window.Visible || _window.WindowState == FormWindowState.Minimized)
                try { _tray.ShowBalloonTip(8000, $"Appel — {title}", $"{by} demande qui est prêt. {yes} : prêt · {no} : pas prêt.", ToolTipIcon.Info); } catch { }
        }
    }

    private readonly Dictionary<string, byte[]> _sounds = new();
    private System.Media.SoundPlayer? _soundPlayer;
    /// <summary>Son de l'appel (extrait 1:12 à 1:20 de « Horn war », fourni comme libre de droits), joué une fois à l'arrivée de la question.</summary>
    private void PlayCallHorn() => PlaySound("call-horn.wav", _settings.CallSoundVolume);
    /// <summary>SOS en morse (· · · — — — · · ·, son créé pour Parallax) : à l'envoi d'un SOS et à sa réception en jeu.</summary>
    private void PlaySosMorse() => PlaySound("sos-morse.wav", _settings.SosSoundVolume);

    /// <summary>Joue un son intégré au programme, au volume choisi (le lecteur Windows n'a pas de volume : échantillons 16 bits multipliés).</summary>
    /// <summary>Son intégré (WAV 16 bits) au volume demandé, 0 à 100.</summary>
    private byte[]? ScaledWav(string name, int volume)
    {
        if (!_sounds.TryGetValue(name, out var wav))
        {
            using var stream = typeof(TrayApp).Assembly.GetManifestResourceStream(name);
            if (stream == null) return null;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            _sounds[name] = wav = ms.ToArray();
        }
        var data = (byte[])wav.Clone();
        var k = Math.Clamp(volume, 0, 100) / 100.0;
        for (var i = WavDataOffset(data); i + 1 < data.Length; i += 2)
        {
            var v = (short)(data[i] | (data[i + 1] << 8));
            var s2 = (short)Math.Clamp(v * k, short.MinValue, short.MaxValue);
            data[i] = (byte)(s2 & 0xFF);
            data[i + 1] = (byte)((s2 >> 8) & 0xFF);
        }
        return data;
    }

    private void PlaySound(string name, int volume)
    {
        try
        {
            if (Math.Clamp(volume, 0, 100) == 0) return;
            var data = ScaledWav(name, volume);
            if (data == null) return;
            _soundPlayer?.Stop();
            _soundPlayer?.Dispose();
            _soundPlayer = new System.Media.SoundPlayer(new MemoryStream(data));
            _soundPlayer.Play();
        }
        catch (Exception ex) { Diagnostic.Log("Son " + name + " : " + ex.Message); }
    }

    /// <summary>Début des échantillons dans un fichier WAV (après le bloc « data »).</summary>
    private static int WavDataOffset(byte[] wav)
    {
        for (var i = 12; i + 8 <= wav.Length;)
        {
            var id = System.Text.Encoding.ASCII.GetString(wav, i, 4);
            var size = BitConverter.ToInt32(wav, i + 4);
            if (id == "data") return i + 8;
            i += 8 + size + (size & 1);
        }
        return 44;
    }

    private void AnswerCall(string answer)
    {
        if (_pendingCall is not { } pc) return;
        _pendingCall = null;
        _alertOverlay.Remove("call:" + pc.Call);
        _window.Post("callDone", new { call = pc.Call });
        _ = Task.Run(async () =>
        {
            var err = await _relay.SendOpAsync(pc.Raid, "answer", null, pc.Call, answer);
            _window.BeginInvoke(new Action(() =>
            {
                if (err != null) Toast(err == "appel_termine" ? "Cet appel est terminé." : "Réponse non envoyée (" + err + ").", "error");
                else
                {
                    Toast(answer == "pret" ? "Réponse envoyée : prêt." : "Réponse envoyée : pas prêt.", "success");
                    if (Binds.GameRunning())
                        _alertOverlay.Add(new AlertView(Guid.NewGuid().ToString(), "appel", answer == "pret" ? "Vous êtes prêt ✓" : "Vous n’êtes pas prêt", pc.Title, null, false, DateTime.UtcNow, 4));
                }
            }));
        });
    }

    /* --------------------------------------------- alertes : SOS, marqueurs, ordres et messages */
    private static bool IsOfficer() => AuthService.Profile?.Grade is "officier" or "direction";

    private async Task SendAlertAsync(Dictionary<string, object?> alert)
    {
        if (!AuthService.SignedIn) { Toast("Connectez-vous avec Discord pour envoyer une alerte.", "error"); return; }
        var kind = alert.TryGetValue("kind", out var k) ? k as string : null;
        // Ordres et messages : officiers et plus, ou chef de sortie vers sa sortie (vérifié par le relais)
        if (kind is "ordre" or "message" && !IsOfficer() && !alert.ContainsKey("raid_id")) { Toast("Les ordres et messages sont réservés aux officiers.", "error"); return; }
        if (!_relay.Connected) { AlertRefusedToast("relais_injoignable"); return; }
        // État tout frais pour le relais (vaisseau, lieu, coque) juste avant l'alerte
        _relayLast = null;
        await PresenceTickAsync(true);
        var err = await _relay.SendAlertAsync(alert);
        if (err != null) { AlertRefusedToast(err); return; }
        if (kind == "sos") PlaySosMorse();
        var label = kind switch { "sos" => "SOS envoyé à la corpo", "cible" => "Cible signalée", "soins" => "Demande de soins envoyée", "transport" => "Demande de transport envoyée", "ordre" => "Ordre envoyé", _ => "Message envoyé" };
        Toast(label + ".", "success");
        if (_window.Visible && _window.WindowState != FormWindowState.Minimized) return;
        // Confirmation discrète en jeu
        _alertOverlay.Add(new AlertView(Guid.NewGuid().ToString(), kind ?? "message", label, "Reçu par les membres en jeu.", null, false, DateTime.UtcNow, 4));
    }

    private void AlertRefusedToast(string why) => Toast(why switch
    {
        "patience" => "Patientez quelques secondes avant de renvoyer la même alerte.",
        "officiers_seulement" => "Les ordres et messages sont réservés aux officiers.",
        "message_vide" => "Écrivez un message.",
        "relais_injoignable" => "Relais de la corpo injoignable : alerte non envoyée.",
        _ => "Alerte non envoyée (" + why + ")."
    }, "error");

    private void OnAlertReceived(System.Text.Json.Nodes.JsonObject a)
    {
        string? S(string n) => a[n] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<string>(out var x) ? x : null;
        double? D(string n) => a[n] is System.Text.Json.Nodes.JsonValue v && v.TryGetValue<double>(out var x) ? x : null;
        var me = AuthService.Profile?.Id;
        // Alerte destinée aux participants d'une sortie : ignorée par les autres
        if (a["to"] is System.Text.Json.Nodes.JsonArray to && to.Count > 0 && S("from") != me && !to.Any(x => x?.GetValue<string>() == me)) return;
        _alertFeed.Insert(0, a);
        if (_alertFeed.Count > 30) _alertFeed.RemoveRange(30, _alertFeed.Count - 30);
        PostAlerts();
        if (S("from") == me || !_settings.AlertsInGame) return;
        var sent = DateTime.TryParse(S("at"), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var t) ? t : DateTime.UtcNow;
        var ttl = (int)(D("ttl") ?? 20);
        var history = a["_history"]?.GetValue<bool>() == true;
        // Alerte en direct : affichée à partir de sa réception (l'horloge du PC peut avoir de l'avance ou du retard
        // sur celle du relais : un PC en retard gardait l'alerte affichée trop longtemps). Historique à la connexion : seulement si encore récente.
        if (history && (DateTime.UtcNow - sent).TotalSeconds > ttl) return;
        var at = history ? (sent > DateTime.UtcNow ? DateTime.UtcNow : sent) : DateTime.UtcNow;
        if (!Binds.GameRunning()) return;                          // seulement pendant une partie
        var kind = S("kind") ?? "message";
        if (kind == "sos") PlaySosMorse();
        var pseudo = S("pseudo") ?? "Un membre";
        var place = string.Join(" · ", new[] { S("ship"), S("location"), S("system") }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct());
        string Pct(double? v) => v == null ? "—" : $"{Math.Round(v.Value * 100)} %";
        var fire = a["fire"]?.GetValue<bool>() == true;
        AlertView view = kind switch
        {
            "sos" => new(S("id")!, kind, $"SOS — {pseudo} a besoin d’aide", place.Length > 0 ? place : "Lieu inconnu",
                S("ship") != null ? $"Coque {Pct(D("hull"))} · Boucliers {Pct(D("shield"))}{(fire ? " · Sous le feu" : "")}" : $"Santé {Pct(D("health"))}{(fire ? " · Sous le feu" : "")}",
                fire || (D("hull") ?? 1) < 0.5 || (D("health") ?? 1) < 0.5, at, ttl),
            "cible" => new(S("id")!, kind, $"Cible repérée — {pseudo}", place, S("text"), false, at, ttl),
            "soins" => new(S("id")!, kind, $"Besoin de soins — {pseudo}", place, $"Santé {Pct(D("health"))}", (D("health") ?? 1) < 0.5, at, ttl),
            "transport" => new(S("id")!, kind, $"Besoin de transport — {pseudo}", place, S("text"), false, at, ttl),
            "ordre" => new(S("id")!, kind, $"{S("title") ?? "Ordre"}{(string.IsNullOrWhiteSpace(S("text")) ? "" : " — " + S("text"))}",
                $"Ordre de {pseudo}{(S("raid") is { } r ? " · " + r : "")}", null, false, at, ttl),
            _ => MessageView(S("id")!, pseudo, S("text") ?? "", S("raid"), at, ttl)
        };
        _alertOverlay.Add(view);
    }

    /// <summary>Message libre sur deux lignes (coupé entre deux mots).</summary>
    private static AlertView MessageView(string id, string pseudo, string text, string? raid, DateTime at, int ttl)
    {
        string l1 = text, l2 = "";
        if (text.Length > 58)
        {
            var cut = text.LastIndexOf(' ', 58);
            if (cut < 30) cut = 58;
            l1 = text[..cut].Trim();
            l2 = text[cut..].Trim();
        }
        return new AlertView(id, "message", $"Message de {pseudo}{(raid != null ? " · " + raid : "")}", l1, l2, false, at, ttl);
    }

    private void PostAlerts() => _window.Post("alerts", new
    {
        feed = _alertFeed,
        live = _relay.Connected,
        officer = IsOfficer(),
        me = AuthService.Profile?.Id,
        raids = _alertRaids
    });

    /// <summary>Officiers : sorties en cours ou proches, avec leurs participants (destinataires d'un ordre).</summary>
    private async Task LoadAlertRaidsAsync()
    {
        if (!IsOfficer() || DateTime.UtcNow - _alertRaidsAt < TimeSpan.FromMinutes(2)) return;
        _alertRaidsAt = DateTime.UtcNow;
        try
        {
            var from = DateTime.UtcNow.AddHours(-8).ToString("yyyy-MM-ddTHH:mm:ssZ");
            var to = DateTime.UtcNow.AddHours(4).ToString("yyyy-MM-ddTHH:mm:ssZ");
            using var doc = await SiteApi.GetAsync($"raids?select=id,title,starts_at,raid_signups(profile_id,status)&status=eq.planned&starts_at=gte.{Uri.EscapeDataString(from)}&starts_at=lte.{Uri.EscapeDataString(to)}&order=starts_at&limit=10");
            var list = new List<object>();
            foreach (var r in doc.RootElement.EnumerateArray())
            {
                var members = r.TryGetProperty("raid_signups", out var su) && su.ValueKind == JsonValueKind.Array
                    ? su.EnumerateArray().Where(x => x.TryGetProperty("status", out var st) && st.GetString() is "present" or "maybe")
                        .Select(x => x.GetProperty("profile_id").GetString()!).ToArray()
                    : Array.Empty<string>();
                list.Add(new { id = r.GetProperty("id").ToString(), title = r.GetProperty("title").GetString() ?? "Sortie", count = members.Length, members });
            }
            _alertRaids = list;
            PostAlerts();
        }
        catch (Exception ex) { Diagnostic.Log("Alertes (sorties) : " + ex.Message); }
    }

    /// <summary>Relais : nouvel état reçu. Carte en jeu, badge et page Corpo mis à jour sans rien relire.</summary>
    private void OnRelayChanged()
    {
        var rows = _relay.Snapshot();
        if (_relay.Connected)
        {
            // Lignes déjà copiées par Snapshot() : pas de deuxième copie ni de passage par du texte
            var inGame = new System.Text.Json.Nodes.JsonArray(rows.Where(r => r["online"]?.GetValue<bool>() == true && r["in_game"]?.GetValue<bool>() == true)
                .Select(r => (System.Text.Json.Nodes.JsonNode)r.DeepClone()).ToArray());
            using var doc = JsonSerializer.SerializeToDocument(inGame);
            SetCorpoMates(doc.RootElement);
        }
        if (_window.Visible && _window.WindowState != FormWindowState.Minimized) PostCorpo();
        if (_relayWasConnected != _relay.Connected) { _relayWasConnected = _relay.Connected; PostAlerts(); }
        if (_raidInfos.Count > 0) PostRaid(rows);
    }
    private bool _relayWasConnected;

    private void SetCorpoMates(JsonElement array)
    {
        try
        {
            var me = AuthService.Profile?.Id;
            var list = new List<CorpoMate>();
            foreach (var r in array.EnumerateArray())
            {
                string? Str(JsonElement e, string k) => e.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                if (Str(r, "profile_id") == me) continue;
                if (!DateTimeOffset.TryParse(Str(r, "updated_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
                    || DateTimeOffset.UtcNow - at > TimeSpan.FromMinutes(2)) continue;
                var name = r.TryGetProperty("profiles", out var pr) && pr.ValueKind == JsonValueKind.Object ? Str(pr, "pseudo") : null;
                var ship = Str(r, "ship");
                var loco = r.TryGetProperty("locomotion", out var lo) && lo.ValueKind == JsonValueKind.Number ? lo.GetInt32() : 0;
                var what = !string.IsNullOrWhiteSpace(ship) ? ship! : loco switch { 1 => "À pied", 2 => "En EVA", 3 => "Assis", _ => "En jeu" };
                var where = string.Join(", ", new[] { Str(r, "location"), Str(r, "system") }.Where(x => !string.IsNullOrWhiteSpace(x)).Distinct());
                float? hp = r.TryGetProperty("health", out var h) && h.ValueKind == JsonValueKind.Number ? (float)h.GetDouble() : null;
                Dictionary<string, int>? zones = null;
                if (r.TryGetProperty("cards", out var cards) && cards.ValueKind == JsonValueKind.Object
                    && cards.TryGetProperty("blessures", out var bl) && bl.ValueKind == JsonValueKind.Object)
                {
                    zones = new Dictionary<string, int>();
                    if (bl.TryGetProperty("z", out var z) && z.ValueKind == JsonValueKind.Object)
                        foreach (var zz in z.EnumerateObject()) if (zz.Value.ValueKind == JsonValueKind.Number) zones[zz.Name] = zz.Value.GetInt32();
                }
                double? Num(string k) => r.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
                var inShip = !string.IsNullOrWhiteSpace(ship);
                // Sous le feu : touché dans les 12 dernières secondes (même règle que la page Raid)
                var fire = false;
                if (r.TryGetProperty("combat", out var cb) && cb.ValueKind == JsonValueKind.Object && cb.TryGetProperty("hits", out var hitsEl) && hitsEl.ValueKind == JsonValueKind.Array)
                {
                    var nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                    foreach (var hit in hitsEl.EnumerateArray())
                        if (hit.ValueKind == JsonValueKind.Object && hit.TryGetProperty("t", out var ht) && ht.ValueKind == JsonValueKind.Number && nowMs - ht.GetDouble() < 12000) { fire = true; break; }
                }
                var state = fire ? 'f' : inShip ? (Str(r, "qt_state") == "saut" ? 'q' : 'v') : loco switch { 2 => 'e', 3 => 's', _ => 'p' };
                list.Add(new CorpoMate(Str(r, "profile_id") ?? Guid.NewGuid().ToString("N"), name ?? "Membre", what, where, hp, zones)
                {
                    State = state, InShip = inShip,
                    Holo = inShip && HoloStore.Ready ? HoloStore.IdFor(Str(r, "ship_class"), ship) : null,
                    Hull = inShip ? (float?)Num("hull") : null, Shield = inShip ? (float?)Num("shield") : null
                });
            }
            list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            _corpoMates = list;
            TelemetryCards.CorpoValue = new CardValue(list.Count == 0 ? "Personne en jeu" : $"{list.Count} en jeu", list.Count > 0 ? 1 : 0, list.Count > 0 ? null : "w");
        }
        catch (Exception ex) { Diagnostic.Log("Corpo en direct (affichage en jeu) : " + ex.Message); }
    }

    private async Task LoadCorpoAsync()
    {
        if (!AuthService.SignedIn) return;
        // Fenêtre réduite ou cachée dans la barre des tâches : rien à afficher, pas de lecture
        if (!_window.Visible || _window.WindowState == FormWindowState.Minimized) return;
        try
        {
            // Tout vient du relais de la corpo (membres en ligne et hors ligne) : rien n'est lu sur le site
            _corpoSnapshot ??= new();
            PostCorpo();
            await Task.CompletedTask;
        }
        catch (Exception ex) { Diagnostic.Log("Corpo en direct (lecture) : " + ex.Message); }
    }

    /// <summary>Page Corpo : derniers états lus sur le site, remplacés par ceux reçus en direct du relais.</summary>
    private void PostCorpo()
    {
        try
        {
            var byId = new Dictionary<string, System.Text.Json.Nodes.JsonObject>();
            foreach (var r in (_corpoSnapshot ?? new()).OfType<System.Text.Json.Nodes.JsonObject>())
                if (r["profile_id"]?.GetValue<string>() is { } id) byId[id] = (System.Text.Json.Nodes.JsonObject)r.DeepClone();
            foreach (var r in _relay.Snapshot())
                if (r["profile_id"]?.GetValue<string>() is { } id) byId[id] = r;
            if (_corpoSnapshot == null && byId.Count == 0) return;
            var rows = new System.Text.Json.Nodes.JsonArray(byId.Values.OrderByDescending(r => r["updated_at"]?.ToString()).Select(r => (System.Text.Json.Nodes.JsonNode)r).ToArray());
            foreach (var r in rows.OfType<System.Text.Json.Nodes.JsonObject>())
            {
                var id = HoloStore.IdFor(r["ship_class"]?.GetValue<string?>(), r["ship"]?.GetValue<string?>());
                if (id != null && HoloStore.Ready) r["holo"] = id;
                // Personnage avec l'équipement partagé par le membre, redessiné à partir des fichiers du jeu de ce PC
                if (r["equip"] is System.Text.Json.Nodes.JsonArray eq && HoloStore.Ready)
                {
                    var kit = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var e in eq.OfType<System.Text.Json.Nodes.JsonObject>())
                        if (e["s"]?.GetValue<string>() is { Length: > 0 and < 60 } s && e["c"]?.GetValue<string>() is { Length: > 0 and < 120 } c)
                            kit[s] = c;
                    var gm = HoloStore.Models;
                    r["equipNames"] = new System.Text.Json.Nodes.JsonArray(kit.Select(kv => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
                        { ["slot"] = kv.Key, ["name"] = gm?.ItemName(kv.Value) ?? kv.Value }).ToArray());
                }
            }
            var t = _telemetry.Latest;
            var mine = t is { GameState: 3 } ? new { location = t.Place, body = t.Body, system = t.StarSystem } : null;
            _window.Post("corpo", new { rows, mine, me = AuthService.Profile?.Id, share = _settings.ShareLive, live = _relay.Connected, now = DateTime.UtcNow.ToString("o") });
        }
        catch (Exception ex) { Diagnostic.Log("Corpo en direct (affichage) : " + ex.Message); }
    }

    /* ===================================================== connexion Discord */
    private async Task InitAuthAsync()
    {
        _authState = "checking";
        _authError = null;
        PushState();
        _authState = await AuthService.RestoreAsync();
        PushState();
    }

    private async Task RecheckAuthAsync()
    {
        if (AuthService.Profile == null) return;
        try
        {
            _authState = await AuthService.RecheckAsync();
        }
        catch (HttpRequestException)
        {
            return; // hors ligne : on garde l'accès en cours jusqu'à la prochaine vérification
        }
        catch
        {
            _authState = "signed_out";
        }
        PushState();
    }

    private async Task LoginAsync()
    {
        if (_loggingIn) return;
        var env = _window.WebEnvironment;
        if (env == null) { Toast("L’interface n’est pas prête, réessayez dans un instant.", "error"); return; }
        _loggingIn = true;
        _authError = null;
        PushState();
        try
        {
            using var login = new LoginWindow(env, AuthService.BeginLogin());
            login.Show(_window);
            var code = await login.Result;
            if (code == null)
            {
                _authError = login.Error;
                return;
            }
            _authState = await AuthService.CompleteLoginAsync(code);
            if (_authState == "ok") Toast($"Bienvenue, {AuthService.Profile?.DisplayName} !", "success");
        }
        catch (AuthException ex)
        {
            _authError = ex.Message;
        }
        catch (HttpRequestException)
        {
            _authError = "Pas de connexion au site pour le moment. Vérifiez Internet et réessayez.";
        }
        catch (Exception ex)
        {
            _authError = "Connexion impossible : " + ex.Message;
        }
        finally
        {
            _loggingIn = false;
            PushState();
        }
    }

    private async Task LogoutAsync()
    {
        await AuthService.SignOutAsync();
        _authState = "signed_out";
        _authError = null;
        PushState();
    }

    /* ========================================================= mises à jour */
    private void PushUpdate() => _window.Post("update", new
    {
        state = _updateState,
        current = Updater.Current.ToString(),
        version = _update?.Version.ToString(),
        notes = _update?.Notes,
        progress = _updateProgress,
        error = _updateError,
        auto = _settings.AutoUpdate,
        autoNote = _updateAutoNote,
        banner = _updateState != "error" || _updateErrorVisible,
        page = Updater.ReleasesPage
    });

    private async Task CheckUpdateAsync(bool verbose)
    {
        if (_updateState is "checking" or "downloading") return;
        _updateState = "checking";
        _updateError = null;
        _updateErrorVisible = verbose;
        PushUpdate();
        try
        {
            _update = await Updater.CheckAsync();
            _updateState = _update != null ? "available" : "none";
            if (_update != null && _settings.AutoUpdate)
            {
                PushUpdate();
                TryAutoInstall();
                return;
            }
            if (_update != null && (!_window.Visible || _window.WindowState == FormWindowState.Minimized))
                _tray.ShowBalloonTip(6000, "Mise à jour disponible", $"Parallax Signature {_update.Version} est disponible. Ouvrez la fenêtre pour l’installer.", ToolTipIcon.Info);
            else if (verbose && _update == null) Toast($"Vous avez la dernière version ({Updater.Current}).", "success");
        }
        catch (Exception ex)
        {
            _updateState = "error";
            _updateError = ex is HttpRequestException { StatusCode: System.Net.HttpStatusCode.NotFound }
                ? "Recherche impossible : la page des versions n’est pas publique."
                : ex is HttpRequestException
                    ? "Recherche impossible : pas de connexion à GitHub pour le moment. Nouvel essai automatique plus tard."
                    : "Recherche impossible : " + ex.Message;
        }
        PushUpdate();
    }

    /// <summary>Mise à jour automatique : tout de suite si le jeu est fermé, sinon dès sa fermeture.</summary>
    private void TryAutoInstall()
    {
        if (_update == null || !_settings.AutoUpdate || _updateState is "downloading") { _autoPending = false; return; }
        if (Binds.GameRunning())
        {
            if (!_autoPending) Diagnostic.Log($"Mise à jour {_update.Version} : installation automatique à la fermeture du jeu");
            _autoPending = true;
            _updateAutoNote = "Installation automatique dès que Star Citizen sera fermé.";
            PushUpdate();
            return;
        }
        _autoPending = false;
        _updateAutoNote = null;
        Diagnostic.Log($"Mise à jour {_update.Version} : installation automatique");
        try { _tray.ShowBalloonTip(5000, "Mise à jour de Parallax Signature", $"Installation de la version {_update.Version}… Le programme redémarre tout seul dans quelques secondes.", ToolTipIcon.Info); } catch { /* bulle indisponible */ }
        _ = InstallUpdateAsync();
    }

    private async Task InstallUpdateAsync()
    {
        if (_update == null || _updateState == "downloading") return;
        _updateState = "downloading";
        _updateProgress = 0;
        _updateError = null;
        _updateErrorVisible = true;
        PushUpdate();
        try
        {
            var progress = new Progress<double>(p => { _updateProgress = p; PushUpdate(); });
            var file = await Updater.DownloadAsync(_update, progress);
            Updater.ApplyAndRestart(file);
            Quit();
        }
        catch (UnauthorizedAccessException)
        {
            _updateState = "error";
            _updateError = "Le dossier du programme est protégé en écriture. Placez ParallaxSignature.exe dans un dossier personnel (par exemple Documents), ou téléchargez la nouvelle version depuis GitHub.";
            PushUpdate();
        }
        catch (Exception ex)
        {
            _updateState = "error";
            _updateError = "Mise à jour impossible : " + ex.Message;
            PushUpdate();
        }
    }

    /* ================================================================ divers */
    private async Task RefreshDataAsync(bool verbose)
    {
        var ok = await SignatureData.RefreshAsync();
        await LoadShareRaidStatsAsync();
        PushState();
        if (verbose)
            Toast(ok ? $"Signatures à jour : données du jeu {SignatureData.GameVersion ?? ""}, {SignatureData.Current.Count} minerais."
                     : "Le site est injoignable : les dernières signatures connues restent utilisées.", ok ? "success" : "error");
    }

    public static void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* pas de navigateur */ }
    }

    /// <summary>Toutes les 10 s : le jeu tourne-t-il en administrateur alors que le programme non ?</summary>
    /* Binds du jeu (onglet « Binds » de Mon profil, page du site affichée dans le programme) ---------- */

    private void PostBinds(object payload)
    {
        try { _window.BeginInvoke(new Action(() => _window.Post("binds", payload))); } catch { }
    }

    private object BindsData(string live, string? message = null, string? kind = null) => new
    {
        op = "data",
        ok = true,
        message,
        kind,
        gameRunning = Binds.GameRunning(),
        maps = Binds.Catalog(live),
        user = Binds.UserBinds(live),
        pending = Binds.Pending(),
        backups = Binds.Backups(),
        joysticks = Binds.Joysticks(live).Select(j => new { j.instance, j.product })
    };

    private void HandleBinds(JsonElement m)
    {
        var op = m.TryGetProperty("op", out var o) ? o.GetString() : null;
        if (op == "joyCapture")
        {
            _bindJoyCapture = _joy.Available;
            _bindJoyStart = (_joy.Messages, _joy.Reports, _joy.Presses);
            Diagnostic.Log($"Binds : attente d'un bouton de joystick (lecture des manettes {(_joy.Available ? "active" : "indisponible")})");
            if (!_joy.Available) PostBinds(new { op = "joy", ok = false, error = "Windows ne donne pas accès aux joysticks sur ce PC." });
            return;
        }
        if (op is "joyCancel" or "joyStatus")
        {
            Diagnostic.Log($"Binds : pendant l'attente, {_joy.Messages - _bindJoyStart.m} messages de Windows, {_joy.Reports - _bindJoyStart.r} rapports de manette, {_joy.Presses - _bindJoyStart.p} appuis détectés{(_bindJoyCapture ? "" : " (attente déjà terminée)")}");
            if (op == "joyCancel") _bindJoyCapture = false;
            return;
        }
        _ = Task.Run(() =>
        {
            try
            {
                var live = Binds.LiveFolder(LogWatcher.FindGameLog(_settings.GameLogPath))
                           ?? throw new InvalidOperationException("dossier de Star Citizen introuvable (lancez le jeu une fois avec Parallax Signature ouvert)");
                string Str(string k) => m.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
                switch (op)
                {
                    case "get":
                        PostBinds(BindsData(live));
                        break;
                    case "set":
                        var msg = Binds.Submit(live, new Binds.Change(Str("map"), Str("action"), Str("dev"), Str("input")));
                        Diagnostic.Log($"Binds : {Str("map")}/{Str("action")} {Str("dev")} → « {Str("input")} »");
                        PostBinds(BindsData(live, msg, "success"));
                        break;
                    case "cancelPending":
                        Binds.ClearPending();
                        PostBinds(BindsData(live, "Changements en attente annulés.", "success"));
                        break;
                    case "restore":
                        PostBinds(BindsData(live, Binds.Restore(live, Str("name")), "success"));
                        break;
                }
            }
            catch (Exception ex)
            {
                Diagnostic.Log("Binds : " + ex.Message);
                PostBinds(new { op = "error", ok = false, error = ex.Message });
            }
        });
    }

    private void BindJoyCaptured(string id, string label)
    {
        // Toujours répondre à la page, même si la lecture du fichier du jeu échoue (sinon l'onglet attend sans rien dire)
        var colon = id.LastIndexOf(':');
        var part = colon > 0 ? id[(colon + 1)..] : "";
        var button = int.TryParse(part, out var b) ? b : 0;
        var hat = System.Text.RegularExpressions.Regex.IsMatch(part, @"^hat\d_(up|down|left|right)$") ? part : null;
        var input = hat ?? (button > 0 ? $"button{button}" : null);
        var instance = 0;
        try
        {
            var live = Binds.LiveFolder(LogWatcher.FindGameLog(_settings.GameLogPath));
            if (live != null && colon > 0) instance = Binds.InstanceFor(live, id[..colon]);
        }
        catch (Exception ex) { Diagnostic.Log("Binds : numéro du joystick introuvable · " + ex.Message); }
        Diagnostic.Log($"Binds : {label} → js{instance}_{input}");
        PostBinds(new { op = "joy", ok = input != null, button, input, instance, label, error = input != null ? null : "bouton non reconnu" });
    }

    private void FlushBinds()
    {
        if (Binds.Pending().Count == 0) return;
        var live = Binds.LiveFolder(LogWatcher.FindGameLog(_settings.GameLogPath));
        if (live == null) return;
        try
        {
            var n = Binds.FlushPending(live);
            if (n > 0) { Toast($"Star Citizen fermé : {n} changement{(n > 1 ? "s" : "")} de touches appliqué{(n > 1 ? "s" : "")}.", "success"); PostBinds(BindsData(live)); }
        }
        catch (Exception ex) { Diagnostic.Log("Binds en attente : " + ex.Message); }
    }

    private void CheckElevation()
    {
        bool? game;
        try { game = Elevation.GameIsAdmin(); } catch { game = null; }
        if (game == _gameAdmin) return;
        _gameAdmin = game;
        Diagnostic.Log($"Droits : jeu {(game == null ? "non lancé" : game == true ? "administrateur" : "normal")} · programme {(Elevation.SelfIsAdmin ? "administrateur" : "normal")}");
        PushState();
        if (game == true && !Elevation.SelfIsAdmin && !_elevationWarned)
        {
            _elevationWarned = true;
            _tray.ShowBalloonTip(10000, "Touches bloquées en jeu",
                "Star Citizen tourne en administrateur : Windows bloque vos touches pour Parallax Signature quand le jeu est au premier plan. Ouvrez le programme et cliquez sur « Relancer en administrateur ».",
                ToolTipIcon.Warning);
        }
    }

    /* ============================================== télémétrie officielle du jeu */
    private string? GameLogForSetup() => LogWatcher.FindGameLog(_settings.GameLogPath) ?? _settings.GameLogPath;

    private void StartTelemetry() => _telemetry.Start(() => TelemetrySetup.GameLogs(GameLogForSetup()), () => _settings.TelemetryPassphrase);

    /// <summary>Image de télémétrie avec un vaisseau, si le choix automatique de la zone est actif.</summary>
    private TelemetryFrame? TelemetryShip() =>
        _settings.TelemetryEnabled && _settings.TelemetryAutoZone && _telemetry.Latest is { GameState: 3, HasVehicle: true } f && f.ShipKey != null ? f : null;

    private const int OperatorModeMining = 7;   // ACTOR_OPERATOR_MODE_MINING

    /// <summary>Faux seulement si la télémétrie dit que le joueur est assis à un poste qui n'est pas le minage.</summary>
    private bool MiningPanelPossible() =>
        !(_settings.TelemetryEnabled && _telemetry.Latest is { GameState: 3, Locomotion: 3, OperatorMode: int op } && op > 0 && op != OperatorModeMining);

    /// <summary>Vaisseau actuel : télémétrie du jeu si disponible, sinon le journal du jeu.</summary>
    private string? CurrentShip() => TelemetryShip()?.ShipKey ?? _log.CurrentShip;

    private object TelemetryState()
    {
        var folders = TelemetrySetup.ChannelFolders(GameLogForSetup());
        return new
        {
            enabled = _settings.TelemetryEnabled,
            autoZone = _settings.TelemetryAutoZone,
            alerts = _settings.TelemetryAlerts,
            panel = _settings.TelemetryPanel,
            raidShare = _settings.RaidShare,
            status = _settings.TelemetryEnabled ? _telemetry.Status.ToString() : "Off",
            endpoint = _telemetry.Endpoint,
            line = TelemetrySetup.Line,
            passSource = _telemetry.PassphraseSource,
            overlay = new
            {
                cards = SelectedCards(),
                style = _settings.TelemetryStyle,
                corner = _settings.TelemetryCorner,
                scale = _settings.TelemetryScale,
                opacity = _settings.TelemetryOpacity,
                cardBg = _settings.TelemetryCardBg,
                corpoMode = _settings.CorpoOverlayMode,
                corpoCols = _settings.CorpoRaidColumns,
                corpoScale = _settings.CorpoTileScale,
                placed = _settings.TelemetryPositions.Count,
                editing = _telPanel.Editing
            },
            icons = TelemetryCards.Icons,
            colors = TelemetryCards.Colors,
            categories = TelemetryCards.Categories.Select(c => new { id = c.Id, label = c.Label }),
            catalog = TelemetryCards.All.Select(c => new { id = c.Id, cat = c.Cat, sec = c.Section, label = c.Label, icon = c.Icon, color = c.Color }),
            passManual = !string.IsNullOrWhiteSpace(_settings.TelemetryPassphrase),
            folders = folders.Select(d => new { path = d, name = Path.GetFileName(d), on = TelemetrySetup.IsEnabledIn(d) }).ToArray(),
            failed = _telFailed.ToArray(),
            raids = _raidActive.ToArray()
        };
    }

    private void SetTelemetry(string key, bool on)
    {
        switch (key)
        {
            case "enabled":
                {
                    var r = on ? TelemetrySetup.Enable(GameLogForSetup(), _settings) : TelemetrySetup.Disable(GameLogForSetup(), _settings);
                    _settings.TelemetryEnabled = on;
                    _telFailed = on ? r.Failed : new();
                    _settings.Save();
                    if (on)
                    {
                        StartTelemetry();
                        if (r.Folders.Count == 0)
                            Toast("Dossier de Star Citizen introuvable : indiquez le fichier Game.log dans les réglages (Journal du jeu).", "error");
                        else if (r.Failed.Count > 0)
                            Toast("Windows a refusé de modifier user.cfg : ajoutez la ligne à la main (voir Réglages).", "error");
                        else
                            Toast("Télémétrie activée. Relancez Star Citizen pour qu’elle démarre.", "success");
                    }
                    else
                    {
                        _telemetry.Stop();
                        _telPanel.Hide();
                        _alerts.Reset();
                        if (_settings.RaidShare) _ = RaidShareStopAsync();
                        Toast("Télémétrie désactivée (ligne retirée de user.cfg).", "success");
                    }
                    break;
                }
            case "autoZone": _settings.TelemetryAutoZone = on; break;
            case "alerts": _settings.TelemetryAlerts = on; if (!on) _alerts.Reset(); break;
            case "panel": _settings.TelemetryPanel = on; break;
            case "raidShare":
                _settings.RaidShare = on;
                if (on) _ = RaidShareTickAsync(true); else _ = RaidShareStopAsync();
                break;
            default: return;
        }
        _settings.Save();
        PushState();
    }

    // Mort puis réapparition : la santé tombe à 0, puis revient pleine. Le corps est neuf, les blessures disparaissent.
    // (Une réanimation au medpen ne rend qu'une partie de la santé : les blessures restent.)
    private bool _wasDead;
    private void CheckRespawn(TelemetryFrame? f)
    {
        if (f is not { GameState: 3 } || f.HealthCur is not { } cur || f.HealthMax is not { } max || max <= 0) return;
        var ratio = cur / max;
        if (ratio <= 0.001f) { _wasDead = true; return; }
        if (_wasDead && ratio >= 0.98f) _log.ClearInjuries(null);
        _wasDead = false;
    }

    /* ---------------------------------------------- site de la corpo dans la fenêtre */
    public const string SiteRoot = "https://parallax-solutions.org";
    private static readonly HttpClient SiteHttp = new() { Timeout = TimeSpan.FromSeconds(15) };

    /// <summary>
    /// Ticket à usage unique pour ouvrir le site dans la fenêtre sans nouvelle connexion Discord.
    /// Il ouvre une session propre au site : celle du programme n'est jamais transmise.
    /// </summary>
    private async Task SiteTicketAsync(string? next)
    {
        try
        {
            if (!AuthService.SignedIn) throw new InvalidOperationException("Connectez-vous d’abord avec Discord.");
            var token = await AuthService.EnsureTokenAsync();
            using var req = new HttpRequestMessage(HttpMethod.Post, AuthService.SupabaseUrl + "/functions/v1/app-site-ticket");
            req.Headers.Add("apikey", AuthService.PublishableKey);
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
            req.Content = new StringContent("{}", System.Text.Encoding.UTF8, "application/json");
            using var res = await SiteHttp.SendAsync(req);
            var text = await res.Content.ReadAsStringAsync();
            using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "{}" : text);
            var hash = doc.RootElement.TryGetProperty("token_hash", out var h) ? h.GetString() : null;
            var uid = doc.RootElement.TryGetProperty("uid", out var u) ? u.GetString() : null;
            if (!res.IsSuccessStatusCode || hash == null) throw new InvalidOperationException($"Le site n’a pas répondu ({(int)res.StatusCode}).");
            _window.Post("siteTicket", new { ok = true, t = hash, u = uid, next });
        }
        catch (Exception ex)
        {
            Diagnostic.Log("Site dans la fenêtre : " + ex.Message);
            _window.Post("siteTicket", new { ok = false, error = ex.Message, next });
        }
    }

    /// <summary>Menu du site, relu sur le site lui-même pour rester à jour (sinon le menu intégré au programme).</summary>
    private async Task SiteMenuAsync()
    {
        try
        {
            var html = await SiteHttp.GetStringAsync(SiteRoot + "/espace/index.html");
            var i = html.IndexOf("<nav aria-label=\"Espace membre\">", StringComparison.Ordinal);
            var j = i < 0 ? -1 : html.IndexOf("</nav>", i, StringComparison.Ordinal);
            if (i < 0 || j < 0) return;
            _window.Post("siteMenu", new { html = html.Substring(i, j - i + 6) });
        }
        catch (Exception ex) { Diagnostic.Log("Menu du site : " + ex.Message); }
    }

    private bool _gameSeen;
    private DateTime _gameCheck = DateTime.MinValue;

    /// <summary>Star Citizen vient de démarrer : ouvre la fenêtre si le joueur l'a demandé.</summary>
    private void CheckGameStart()
    {
        if (DateTime.UtcNow < _gameCheck) return;
        _gameCheck = DateTime.UtcNow.AddSeconds(2);
        var running = GameScreen.GameWindow() != IntPtr.Zero;
        if (running && !_gameSeen && _settings.OpenOnGameStart)
        {
            Diagnostic.Log("Jeu lancé : ouverture de la fenêtre (réglage « Quand le jeu démarre »)");
            _window.ShowAndFocus();
        }
        _gameSeen = running;
    }

    /* ------------------------------------------------ coups reçus en vaisseau */
    // Une face de bouclier qui baisse = des tirs arrivent de ce côté. La coque n'a qu'une valeur globale dans la télémétrie.
    private float[] _prevFaces = Array.Empty<float>();
    private float? _prevHull;
    private string? _prevShipKey;
    private readonly List<(int Face, long At)> _hits = new();
    private long _hullAt;
    private float _hullLoss;
    private DateTime _fireSentAt;
    private const long FireWindowMs = 12000;

    private static long NowMs => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private bool UnderFire => _hits.Count > 0 || NowMs - _hullAt < FireWindowMs;

    private void CombatTick(TelemetryFrame? f)
    {
        var now = NowMs;
        _hits.RemoveAll(h => now - h.At > FireWindowMs);
        if (now - _hullAt > FireWindowMs) _hullLoss = 0;
        if (f is not { HasVehicle: true } || f.ShipKey != _prevShipKey)
        {
            _prevFaces = f is { HasVehicle: true } ? f.ShieldFaces.ToArray() : Array.Empty<float>();
            _prevHull = f is { HasVehicle: true } ? f.Hull : null;
            _prevShipKey = f?.HasVehicle == true ? f.ShipKey : null;
            if (f is not { HasVehicle: true }) { _hits.Clear(); _hullAt = 0; _hullLoss = 0; }
            return;
        }
        var faces = f.ShieldFaces;
        var n = Math.Min(faces.Count, _prevFaces.Length);
        var dropped = new List<int>();
        var rose = false;
        for (var i = 0; i < n; i++)
        {
            var d = _prevFaces[i] - faces[i];
            if (d > 0.015f) dropped.Add(i);
            else if (d < -0.005f) rose = true;
        }
        var hullDrop = f.Hull is float hh && _prevHull is float phh && phh - hh > 0.0005f;
        // Ce ne sont pas des tirs : toutes les faces qui baissent ensemble (boucliers coupés, mise hors tension, atterrissage),
        // ou une face qui monte pendant que d'autres baissent (répartition des boucliers par le pilote).
        var notHits = !hullDrop && (rose || (n >= 3 && dropped.Count >= n - 1));
        if (!notHits)
            foreach (var i in dropped)
            {
                _hits.RemoveAll(x => x.Face == i);
                _hits.Add((i, now));
            }
        if (f.Hull is float h && _prevHull is float ph && ph - h > 0.0005f)
        {
            _hullLoss = (now - _hullAt < FireWindowMs ? _hullLoss : 0) + (ph - h);
            _hullAt = now;
        }
        _prevFaces = faces.ToArray();
        _prevHull = f.Hull;
        // Sous le feu : la corpo est prévenue toutes les 2 secondes au lieu de 10
        if (UnderFire && _settings.ShareLive && DateTime.UtcNow - _fireSentAt > TimeSpan.FromSeconds(2))
        {
            _fireSentAt = DateTime.UtcNow;
            _ = PresenceTickAsync(true);
        }
    }

    private object? CombatShare(TelemetryFrame? f)
    {
        if (f is not { HasVehicle: true }) return null;
        return new Dictionary<string, object?>
        {
            ["faces"] = f.ShieldFaces.Take(8).Select(v => Math.Round(v, 2)).ToArray(),
            ["hits"] = _hits.Select(h => new { f = h.Face, t = h.At }).ToArray(),
            ["hullAt"] = _hullAt > 0 ? _hullAt : null,
            ["hullLoss"] = _hullLoss > 0 ? Math.Round(_hullLoss, 3) : null,
        };
    }

    /// <summary>Équipement partagé avec la corpo : seulement les noms d'objets du jeu (pas de modèles), pour que chacun le redessine chez lui.</summary>
    private object[]? EquipShare() => _log.Watching
        ? _log.Equipment.Take(24).Select(kv => (object)new { s = kv.Key, c = kv.Value }).ToArray()
        : null;

    private void TelemetryTick()
    {
        CheckGameStart();
        if (_settings.TelemetryEnabled) CombatTick(_telemetry.Latest);
        if (!_settings.TelemetryEnabled)
        {
            HelmetSound(false);
            if (_telPanel.Visible) _telPanel.Hide();
            return;
        }
        var f = _telemetry.Latest;
        CheckRespawn(f);
        // Blessure grave au torse (T3) : l'oxygène du sang varie aussi, casque sur la tête → règle de l'alerte casque plus stricte
        _alerts.TorsoT3 = _log.Injuries.TryGetValue("torso", out var torso) && torso.Tier >= 3;
        if (f != null && _settings.TelemetryAlerts && _alerts.Evaluate(f))
        {
            try { System.Media.SystemSounds.Exclamation.Play(); } catch { /* pas de son */ }
        }
        var alert = _settings.TelemetryAlerts ? _alerts.Current : null;
        _telPanel.HelmetWarning = _settings.TelemetryAlerts ? _alerts.NoHelmet : null;
        // Carte « Corpo en direct » choisie pour l'affichage en jeu : membres relus toutes les 10 s
        // Relais injoignable : la carte Corpo en jeu se vide (plus de lecture sur le site)
        if (!_relay.Connected && _corpoMates.Count > 0) { _corpoMates = new(); TelemetryCards.CorpoValue = new CardValue("Relais injoignable", 0, "w"); }
        SyncCorpoPanel();
        var game = GameScreen.GameWindow();
        var foreground = game != IntPtr.Zero && GetForegroundWindow() == game;
        // Son en boucle seulement quand le bandeau est vraiment à l'écran
        HelmetSound(_telPanel.HelmetWarning != null && !_telPanel.Editing && foreground && f is { GameState: 3, MenuOpen: false });
        if (_telPanel.Editing)
        {
            // Placement en cours : toutes les cartes choisies, même sans valeur, pour pouvoir les placer
            SyncCorpoPanel();
            _telPanel.ShowCards(OverlayCards(f, true), _settings.TelemetryStyle, _settings.TelemetryCorner, _settings.TelemetryScale, _settings.TelemetryOpacity,
                Positions(), null, false, GameScreen.Bounds(), _settings.TelemetryCardBg);
        }
        else if (foreground && f is { GameState: 3, MenuOpen: false })
        {
            var cards = _settings.TelemetryPanel ? OverlayCards(f) : new List<(CardDef, CardValue)>();
            _telPanel.ShowCards(cards, _settings.TelemetryStyle, _settings.TelemetryCorner, _settings.TelemetryScale, _settings.TelemetryOpacity,
                Positions(), alert?.Text, alert?.Major ?? false, GameScreen.Bounds(), _settings.TelemetryCardBg);
        }
        else if (_telPanel.Visible) _telPanel.Hide();

        // Fenêtre du programme : 2 fois par seconde, seulement quand elle est affichée
        if (++_telUiTick % 2 == 0 && _window.Visible && _window.WindowState != FormWindowState.Minimized)
            _window.Post("telemetry", TelemetryView(f));
    }

    private static string? QtLabel(int s) => s switch
    {
        1 => "arret", 2 => "pret", 3 => "chargement", 4 => "saut", 5 => "refroidissement", _ => null
    };

    private IReadOnlyList<string> SelectedCards() => _settings.TelemetryCards ?? TelemetryCards.DefaultSelection.ToList();

    /// <summary>Cartes choisies pour l'affichage en jeu, dans l'ordre choisi (sans valeur : seulement pendant le placement).</summary>
    private List<(CardDef, CardValue)> OverlayCards(TelemetryFrame? f, bool includeEmpty = false)
    {
        var all = new Dictionary<string, (CardDef Def, CardValue? Value)>();
        foreach (var c in TelemetryCards.Evaluate(f)) all.TryAdd(c.Def.Id, c);
        var list = new List<(CardDef, CardValue)>();
        foreach (var id in SelectedCards())
        {
            if (all.TryGetValue(id, out var c))
            {
                if (c.Value != null) list.Add((c.Def, c.Value));
                else if (includeEmpty) list.Add((c.Def, new CardValue("—")));
            }
            else if (includeEmpty && id.StartsWith("arme:", StringComparison.Ordinal))
                list.Add((new CardDef(id, "armes", "Armes montées", id[5..], "gun", "r", _ => null), new CardValue("—")));
        }
        return list;
    }

    private Dictionary<string, PointF> Positions() =>
        _settings.TelemetryPositions.Where(p => p.Value is { Length: 2 })
            .ToDictionary(p => p.Key, p => p.Key.StartsWith("w:", StringComparison.Ordinal)
                // Largeur choisie pour une carte (1× à 3×) : à ne pas ramener entre 0 et 1 comme une position, sinon la carte reprenait sa taille d'origine
                ? new PointF(Math.Clamp(p.Value[0], 1, 3), 0)
                : new PointF(Math.Clamp(p.Value[0], 0, 1), Math.Clamp(p.Value[1], 0, 1)));

    private void StartPlacement()
    {
        if (!_settings.TelemetryEnabled) return;
        if (!_settings.TelemetryPanel) { _settings.TelemetryPanel = true; _settings.Save(); }
        SyncCorpoPanel();
        _telPanel.ShowCards(OverlayCards(_telemetry.Latest, true), _settings.TelemetryStyle, _settings.TelemetryCorner, _settings.TelemetryScale,
            _settings.TelemetryOpacity, Positions(), null, false, GameScreen.Bounds(), _settings.TelemetryCardBg);
        _telPanel.BeginPlacement(Positions());
        PushState();
    }

    private void OnPlacementDone(Dictionary<string, PointF>? positions)
    {
        if (positions != null)
        {
            _settings.TelemetryPositions = positions.ToDictionary(p => p.Key, p => new[] { p.Value.X, p.Value.Y });
            _settings.Save();
            Toast("Emplacement des cartes enregistré.", "success");
        }
        PushState();
    }

    /* ------------------------------------------------------- blessures */
    private static readonly Dictionary<string, string> ZoneLabels = new()
    {
        ["head"] = "Tête", ["torso"] = "Torse", ["leftArm"] = "Bras gauche", ["rightArm"] = "Bras droit", ["leftLeg"] = "Jambe gauche", ["rightLeg"] = "Jambe droite"
    };

    /// <summary>Texte court (« T2 Bras gauche », « 2 blessures », « Aucune ») et couleur de la blessure la plus grave.</summary>
    private (string Text, string Color) InjurySummary()
    {
        var inj = _log.Injuries;
        if (inj.Count == 0) return ("Aucune", "g");
        var worst = inj.OrderBy(kv => kv.Value.Tier).First();
        var color = worst.Value.Tier == 1 ? "r" : "o";
        return (inj.Count == 1 ? $"T{worst.Value.Tier} {ZoneLabels[worst.Key]}" : $"{inj.Count} blessures", color);
    }

    private object InjuryView() => new
    {
        available = _log.Watching,
        zones = _log.Injuries.ToDictionary(kv => kv.Key, kv => new { t = kv.Value.Tier, at = kv.Value.At.ToString("o") })
    };

    private object TelemetryView(TelemetryFrame? f) => new
    {
        status = _telemetry.Status.ToString(),
        frames = _telemetry.FrameCount,
        endpoint = _telemetry.Endpoint,
        ship = CurrentShip(),
        inGame = f is { GameState: 3 },
        vehicle = f?.HasVehicle ?? false,
        shipKey = f?.ShipKey,
        holo = HoloStore.Ready && f is { HasVehicle: true } ? HoloStore.IdFor(f.ShipKey, f.ShipName) : null,
        hud = f == null ? null : HudView(f),
        equip = EquipView(),
        cards = f == null ? Array.Empty<object>() : TelemetryCards.Evaluate(f).Select(c => (object)new
        {
            id = c.Def.Id, cat = c.Def.Cat, sec = c.Def.Section, label = c.Def.Label, icon = c.Def.Icon,
            color = c.Value?.Color ?? c.Def.Color, text = c.Value?.Text, ratio = c.Value?.Ratio
        }).ToArray()
    };

    /// <summary>Équipement lu dans le journal, avec les noms du jeu.</summary>
    private object[] EquipView()
    {
        var gm = HoloStore.Models;
        return _log.Equipment.Select(kv => (object)new { slot = kv.Key, cls = kv.Value, name = gm?.ItemName(kv.Value) ?? kv.Value }).ToArray();
    }

    /// <summary>Valeurs brutes pour les HUD Vol et À pied (affichage seulement, rien n'agit sur le jeu).</summary>
    /// <summary>Nom lisible d'une arme de vaisseau : « AMRS_LaserCannon_S2_98964143074 » -> nom du jeu, sinon « LaserCannon S2 ».</summary>
    private static string WeaponName(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "Arme";
        var cls = System.Text.RegularExpressions.Regex.Replace(raw.Trim(), @"_\d{5,}$", "");
        if (HoloStore.Models?.ItemName(cls) is { Length: > 0 } n) return n;
        var parts = cls.Split('_', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1 && parts[0].Length <= 4 && parts[0].All(char.IsUpper)) parts = parts[1..];   // fabricant (AMRS, BEHR…)
        return System.Text.RegularExpressions.Regex.Replace(string.Join(" ", parts), "(?<=[a-z])(?=[A-Z])", " ");
    }

    private object HudView(TelemetryFrame f)
    {
        static float? R(float? c, float? m) => c is float cv && m is float mv && mv > 0 ? cv / mv : null;
        return new
        {
            ship = string.IsNullOrWhiteSpace(f.ShipName) ? f.ShipKey : f.ShipName,
            maker = f.Manufacturer,
            speed = f.Speed, alt = f.Altitude, radarAlt = f.RadarAltitude, vs = f.VerticalSpeed, heading = f.Heading,
            g = f.GCurrent, gMax = f.GMax, hull = f.Hull, shield = f.ShieldLevel, faces = f.ShieldFaces,
            hits = _hits.Select(x => new { f = x.Face, t = x.At }).ToArray(), hullAt = _hullAt > 0 ? _hullAt : (long?)null,
            h2 = f.Hydrogen, qf = f.QuantumFuel, boost = f.BoostReserve, boosting = f.BoostEngaged,
            mode = f.MasterMode, gear = f.Gear, lights = f.Lights, doorLock = f.DoorLock, landed = f.Landed,
            qt = f.QtState, qtSpool = f.QtSpool, qtDest = f.QtDestination, qtEta = f.QtEta, qtLeft = f.QtRemaining,
            weapons = f.Weapons.Select(w => new { n = WeaponName(w.Name), on = w.Powered }), preset = f.WeaponPreset, gimbals = f.GimbalsLocked,
            decoys = f.Decoys, noise = f.Noise,
            ann = f.Annunciators, assists = f.Assists,
            health = R(f.HealthCur, f.HealthMax), o2 = R(f.OxygenCur, f.OxygenMax), hunger = R(f.HungerCur, f.HungerMax), thirst = R(f.ThirstCur, f.ThirstMax),
            bodyTemp = f.BodyTemp, heart = f.HeartRate, gravity = f.Gravity, pressure = f.Pressure, intox = f.Intoxication,
            extTemp = f.ExternalTemp, rad = f.Radiation, breathable = f.Breathable, crime = f.CrimeStat, armistice = f.Armistice,
            jurisdiction = f.Jurisdiction, loco = f.Locomotion, place = f.Place, body = f.Body, system = f.StarSystem,
            contract = f.ContractTitle, objective = f.ContractObjective,
            helmet = _telPanel.HelmetWarning != null
        };
    }

    /* --------------------------------------------- raids : équipage en direct */
    /// <summary>Envoie au site le vaisseau, le lieu et l'état du saut quantique, seulement pendant un raid où le membre est inscrit.</summary>
    private async Task RaidShareTickAsync(bool force)
    {
        if (_raidBusy || !_settings.RaidShare || !_settings.TelemetryEnabled || !AuthService.SignedIn) return;
        if (!force && DateTime.UtcNow < _raidPauseUntil) return;
        var f = _telemetry.Latest;
        var inGame = f is { GameState: 3 };
        var payload = new Dictionary<string, object?>
        {
            ["in_game"] = inGame,
            ["ship"] = inGame && f!.HasVehicle ? (string.IsNullOrWhiteSpace(f.ShipName) ? f.ShipKey : f.ShipName) : null,
            ["location"] = inGame ? f!.Place : null,
            ["system"] = inGame ? f!.StarSystem : null,
            ["qt_state"] = inGame && f!.HasVehicle ? QtLabel(f.QtState) : null,
            ["qt_destination"] = inGame && f!.QtState == 4 ? f.QtDestination : null,
            ["hull"] = inGame && f!.HasVehicle ? f.Hull : null
        };
        _ = LoadShareRaidStatsAsync();
        try { if (RaidStatsPayload() is { } rs) payload["stats"] = rs; } catch { /* relais pas prêt */ }
        var key = JsonSerializer.Serialize(payload);
        // Sans raid en cours, on ne revérifie qu'une fois par minute ; sinon envoi si changement, et au moins toutes les 45 s
        var idle = _raidActive.Count == 0 ? 60 : 45;
        if (!force && key == _raidLastSent && (DateTime.UtcNow - _raidLastAt).TotalSeconds < idle) return;
        if (!force && _raidActive.Count == 0 && (DateTime.UtcNow - _raidLastAt).TotalSeconds < 60) return;
        _raidBusy = true;
        try
        {
            // Sorties en cours où le membre est inscrit : lues sur le site toutes les 5 minutes (ce n'est pas de la télémétrie)
            if (force || DateTime.UtcNow - _raidListAt > TimeSpan.FromMinutes(5))
            {
                _raidListAt = DateTime.UtcNow;
                _raidIds = await LoadMyActiveRaidsAsync();
                var titles = _raidIds.Select(r => r.Title).ToList();
                if (!titles.SequenceEqual(_raidActive)) { _raidActive = titles; PushState(); }
            }
            // L'état partagé part sur le relais de la corpo, plus sur le site
            if (_raidIds.Count > 0)
            {
                payload["raids"] = _raidIds.Select(r => r.Id).ToArray();
                _ = _relay.SendRaidAsync(payload);
            }
            else if (_raidLastSent != null) _ = _relay.SendRaidAsync(new Dictionary<string, object?> { ["stop"] = true });
            _raidLastSent = _raidIds.Count > 0 ? key : null;
            _raidLastAt = DateTime.UtcNow;
        }
        catch (Exception ex)
        {
            Diagnostic.Log("Partage raid : " + ex.Message);
            _raidPauseUntil = DateTime.UtcNow.AddMinutes(5);
            _raidLastAt = DateTime.UtcNow;
        }
        finally { _raidBusy = false; }
    }

    private async Task RaidShareStopAsync()
    {
        _raidActive = new();
        _raidLastSent = null;
        _raidIds = new();
        if (!AuthService.SignedIn) return;
        await _relay.SendRaidAsync(new Dictionary<string, object?> { ["stop"] = true });
    }

    private List<(string Id, string Title)> _raidIds = new();

    /* ---------- Bilan de raid : compteurs du journal du jeu pendant l'opération en cours (si le membre partage ses statistiques) ---------- */
    private bool? _shareRaidStats;                       // lu sur le profil du site (null = pas encore lu)
    private DateTime _shareRaidReadAt = DateTime.MinValue;
    private readonly object _raidStatGate = new();
    private string? _raidStatKey;                         // opération comptée : raid + heure de lancement
    private int _raidKills, _raidDeaths, _raidLost;

    /// <summary>Opération lancée et pas terminée, sur une sortie où le membre est inscrit.</summary>
    private (string Raid, string Key)? RunningOp()
    {
        var ops = _relay.Ops();
        foreach (var (id, _) in _raidIds)
            if (ops.TryGetValue(id, out var op) && op["started_at"] is System.Text.Json.Nodes.JsonNode st && op["ended_at"] == null)
                return (id, id + "|" + st.ToString());
        return null;
    }
    private void OnRaidStat(string metric, double value)
    {
        if (_shareRaidStats != true) return;
        var kind = metric switch
        {
            "ship_kills_npc" or "ship_kills_player" or "fps_kills_npc" or "fps_kills_player" => 'k',
            "deaths" => 'd', "ships_lost" => 'l', _ => ' '
        };
        if (kind == ' ') return;
        (string Raid, string Key)? op;
        try { op = RunningOp(); } catch { return; }
        if (op == null) return;
        lock (_raidStatGate)
        {
            if (_raidStatKey != op.Value.Key) { _raidStatKey = op.Value.Key; _raidKills = _raidDeaths = _raidLost = 0; }
            var n = (int)Math.Max(0, Math.Round(value));
            if (kind == 'k') _raidKills += n; else if (kind == 'd') _raidDeaths += n; else _raidLost += n;
        }
    }
    /// <summary>Compteurs envoyés au relais avec l'état du raid (seulement si le membre partage ses statistiques).</summary>
    private Dictionary<string, object?>? RaidStatsPayload()
    {
        if (_shareRaidStats != true) return null;
        var op = RunningOp();
        if (op == null) return null;
        lock (_raidStatGate)
        {
            if (_raidStatKey != op.Value.Key) { _raidStatKey = op.Value.Key; _raidKills = _raidDeaths = _raidLost = 0; }
            return new() { ["raid"] = op.Value.Raid, ["kills"] = _raidKills, ["deaths"] = _raidDeaths, ["ships_lost"] = _raidLost };
        }
    }
    private async Task SetRaidStatsAsync(bool on)
    {
        try
        {
            using var _ = await SiteApi.RpcAsync("set_raid_stats_sharing", new { p_on = on });
            _shareRaidStats = on;
            _shareRaidReadAt = DateTime.UtcNow;
            Toast(on ? "Vos statistiques apparaîtront dans les bilans de raid." : "Vos statistiques ne sont plus affichées dans les bilans de raid.", "success");
        }
        catch (Exception ex) { Toast("Réglage non enregistré : " + ex.Message, "error"); }
        PushState();
    }
    private async Task LoadShareRaidStatsAsync(bool force = false)
    {
        if (!AuthService.SignedIn || AuthService.Profile == null) return;
        if (!force && DateTime.UtcNow - _shareRaidReadAt < TimeSpan.FromMinutes(10)) return;
        _shareRaidReadAt = DateTime.UtcNow;
        try
        {
            using var doc = await SiteApi.GetAsync($"profiles?select=share_raid_stats&id=eq.{AuthService.Profile.Id}");
            var row = doc.RootElement.EnumerateArray().FirstOrDefault();
            var v = row.ValueKind == JsonValueKind.Object && row.TryGetProperty("share_raid_stats", out var x) && x.ValueKind == JsonValueKind.True;
            if (_shareRaidStats != v) { _shareRaidStats = v; PushState(); }
        }
        catch { /* site injoignable : on réessaiera */ }
    }
    private DateTime _raidListAt;

    /// <summary>Sorties prévues où le membre est inscrit (présent ou peut-être), de 30 min avant à 1 h après la fin.</summary>
    private async Task<List<(string Id, string Title)>> LoadMyActiveRaidsAsync()
    {
        var me = AuthService.Profile?.Id;
        if (me == null) return new();
        try
        {
            var from = DateTime.UtcNow.AddDays(-1).ToString("yyyy-MM-ddTHH:mm:ssZ");
            var to = DateTime.UtcNow.AddMinutes(30).ToString("yyyy-MM-ddTHH:mm:ssZ");
            using var doc = await SiteApi.GetAsync($"raids?select=id,title,starts_at,duration_minutes,raid_signups!inner(profile_id,status)&raid_signups.profile_id=eq.{me}&raid_signups.status=in.(present,maybe)&status=eq.planned&ended_at=is.null&starts_at=gte.{Uri.EscapeDataString(from)}&starts_at=lte.{Uri.EscapeDataString(to)}&limit=10");
            var list = new List<(string, string)>();
            foreach (var r in doc.RootElement.EnumerateArray())
            {
                if (!DateTime.TryParse(r.GetProperty("starts_at").GetString(), null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var start)) continue;
                var mins = r.TryGetProperty("duration_minutes", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetInt32() : 120;
                var now = DateTime.UtcNow;
                if (now < start.AddMinutes(-30) || now > start.AddMinutes(mins + 60)) continue;
                list.Add((r.GetProperty("id").GetString() ?? "", r.GetProperty("title").GetString() ?? "Sortie"));
            }
            return list;
        }
        catch (Exception ex) { Diagnostic.Log("Partage raid (sorties) : " + ex.Message); return _raidIds; }
    }

    private void Quit()
    {
        _window.Quitting = true;
        ExitThread();
    }

    protected override void ExitThreadCore()
    {
        _window.Quitting = true;
        _tray.Visible = false;
        HelmetSound(false);
        _tray.Dispose();
        _hotkeys.Dispose();
        _log.Dispose();
        _refresh.Dispose();
        _updateTimer.Dispose();
        _autoUpdateTimer.Dispose();
        _alertOverlay.Dispose();
        _authTimer.Dispose();
        _statsTimer.Dispose();
        _sessionTimer.Dispose();
        _presenceTimer.Dispose();
        _valueTimer.Dispose();
        _elevationTimer.Dispose();
        _joy.Dispose();
        _valuePanel.Dispose();
        _telTimer.Dispose();
        _raidTimer.Dispose();
        _telemetry.Dispose();
        _telPanel.Dispose();
        _stats.Save();
        if (_settings.ShareStats == true && AuthService.SignedIn)
        {
            try { Task.Run(() => _stats.FlushAsync()).Wait(TimeSpan.FromSeconds(4)); } catch { /* envoi au prochain lancement */ }
            try { Task.Run(() => _sessions.TickAsync(true, true)).Wait(TimeSpan.FromSeconds(4)); } catch { /* envoyée au prochain lancement (logbackups) */ }
        }
        if (_settings.ShareLive && _relay.Connected)
        {
            try { Task.Run(() => _relay.SendAsync(new { t = "p", p = new { online = false } })).Wait(TimeSpan.FromSeconds(2)); } catch { /* hors ligne au bout de 30 s de toute façon */ }
        }
        _relay.Dispose();
        _overlay.Dispose();
        _window.Dispose();
        base.ExitThreadCore();
    }
}
