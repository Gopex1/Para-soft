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
    private readonly OverlayForm _overlay = new();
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

    // Mises à jour
    private UpdateInfo? _update;
    private string _updateState = "idle";   // idle | checking | none | available | downloading | error
    private double _updateProgress;
    private string? _updateError;
    private bool _updateErrorVisible;   // une vérification automatique ratée ne s'affiche pas en bandeau
    private readonly System.Windows.Forms.Timer _updateTimer = new() { Interval = 6 * 60 * 60 * 1000 };

    public TrayApp(EventWaitHandle showEvent, bool afterUpdate)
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
        _window.Message += OnUiMessage;

        // Un second lancement (menu Démarrer, raccourci) affiche la fenêtre déjà ouverte
        ThreadPool.RegisterWaitForSingleObject(showEvent,
            (_, _) => _overlay.BeginInvoke(new Action(() => _window.ShowAndFocus())), null, Timeout.Infinite, false);

        // Raccourci dans le menu Démarrer (recherche Windows, épinglage à la barre des tâches)
        Shortcuts.Create(Shortcuts.StartMenuPath);
        if (File.Exists(Shortcuts.DesktopPath)) Shortcuts.Create(Shortcuts.DesktopPath);

        _hotkeys.Pressed += id =>
        {
            if (id == HotkeyWindow.ReadId) _ = ReadAsync(0);
            else if (id == HotkeyWindow.ZoneId) _ = TargetZoneAsync(0);
        };
        RegisterHotkeys();

        _log.RefineryCompleted += msg =>
        {
            _refinery.Insert(0, new RefineryEntry(msg, DateTime.Now));
            _tray.ShowBalloonTip(8000, "Raffinage terminé", msg, ToolTipIcon.Info);
            _overlay.ShowMessage("Raffinage terminé", new[] { msg }, null, ResultKind.Info, _settings);
            PushState();
        };
        StartLogWatcher();

        _ = RefreshDataAsync(false);
        _refresh.Tick += (_, _) => _ = RefreshDataAsync(false);
        _refresh.Start();

        // La fenêtre est toujours présente dans la barre des tâches (réduite si demandé)
        if (_settings.StartMinimized && !afterUpdate) _window.WindowState = FormWindowState.Minimized;
        _window.Show();

        if (afterUpdate)
            _tray.ShowBalloonTip(6000, "Parallax Signature mis à jour", $"Version {Updater.Current} installée.", ToolTipIcon.Info);

        _ = InitAuthAsync();
        _authTimer.Tick += (_, _) => _ = RecheckAuthAsync();
        _authTimer.Start();

        _updateTimer.Tick += (_, _) => _ = CheckUpdateAsync(false);
        _updateTimer.Start();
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
        if (problems.Count > 0)
            _tray.ShowBalloonTip(8000, "Touche déjà utilisée",
                $"{string.Join(", ", problems)} est déjà pris par un autre programme. Choisissez une autre touche dans les réglages.", ToolTipIcon.Warning);
        return problems;
    }

    private void StartLogWatcher()
    {
        if (!_settings.RefineryAlerts) { _log.Stop(); return; }
        _log.Start(LogWatcher.FindGameLog(_settings.GameLogPath));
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
                startMinimized = _settings.StartMinimized
            },
            systems = Systems().ToList(),
            zoneSet = _settings.Zone != null,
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
                    _window.Post("result", new { view, preview = (string?)null, store = m.TryGetProperty("store", out var st) && st.GetBoolean() });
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
            case "hotkeyCapture":
                if (m.TryGetProperty("on", out var on) && on.GetBoolean())
                {
                    _hotkeys.Register(HotkeyWindow.ReadId, 0, 0);   // touches libérées pendant la saisie
                    _hotkeys.Register(HotkeyWindow.ZoneId, 0, 0);
                }
                else RegisterHotkeys();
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
            case "openDiagnostic":
                Directory.CreateDirectory(Diagnostic.Folder);
                System.Diagnostics.Process.Start("explorer.exe", Diagnostic.Folder);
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
        _settings.OverlayPosition = Str("overlayPosition", _settings.OverlayPosition);
        _settings.OverlaySeconds = Math.Clamp(Int("overlaySeconds", _settings.OverlaySeconds), 2, 30);
        _settings.RefineryAlerts = Bool("refineryAlerts", _settings.RefineryAlerts);
        _settings.Diagnostic = Bool("diagnostic", _settings.Diagnostic);
        _settings.StartMinimized = Bool("startMinimized", _settings.StartMinimized);
        _settings.Save();
        var problems = RegisterHotkeys();
        StartLogWatcher();
        PushState();
        if (problems.Count > 0) Toast($"{string.Join(", ", problems)} est déjà utilisé par un autre programme : choisissez une autre touche.", "error");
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

    /// <summary>Lecture et ciblage réservés aux membres connectés.</summary>
    private bool RequireAuth()
    {
        if (AuthService.SignedIn) return true;
        _overlay.ShowMessage("Connexion requise", new[] { "Ouvrez Parallax Signature et connectez-vous avec Discord." }, null, ResultKind.Warn, _settings);
        _window.ShowAndFocus();
        return false;
    }

    private async Task ReadAsync(int countdown)
    {
        if (_busy || !RequireAuth()) return;
        if (_settings.Zone == null)
        {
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
            var screen = Screen.PrimaryScreen?.Bounds ?? Rectangle.Empty;
            var result = await Reader.ReadScreenAsync(_settings.Zone.ToScreen(screen), _settings.Diagnostic, Plausible);
            Publish(result, null);
        }
        catch (Exception ex)
        {
            _overlay.ShowMessage("Lecture impossible", new[] { ex.Message }, null, ResultKind.Warn, _settings);
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>Le nombre correspond-il à un minerai connu (vaisseau, véhicule ou à pied) ?</summary>
    private static bool Plausible(int value) => Decoder.Decode(value, SignatureData.Current, "").Plausible;

    private void Publish(ReadResult result, string? prefix)
    {
        var view = Presenter.Describe(result.Value, result.Votes, result.Tries, _settings.StarSystem, "jeu", prefix);
        string? preview = null;
        if (result.Preview != null)
        {
            using var ms = new MemoryStream();
            result.Preview.Save(ms, ImageFormat.Png);
            preview = "data:image/png;base64," + Convert.ToBase64String(ms.ToArray());
            result.Preview.Dispose();
        }
        _overlay.ShowResult(view, _settings);
        if (view.Value != null) History.Add(view);
        _window.Post("result", new { view, preview, store = true });
        PushState();
    }

    private async Task TargetZoneAsync(int countdown)
    {
        if (_busy || !RequireAuth()) return;
        _busy = true;
        try
        {
            await CountdownAsync(countdown, "Capture de l’écran");
            var screen = Screen.PrimaryScreen?.Bounds ?? Rectangle.Empty;
            using var frame = Reader.Capture(screen);   // image figée, en mémoire seulement
            Rectangle? selected;
            using (var selector = new ZoneSelectorForm(frame, screen))
            {
                selector.ShowDialog();
                selected = selector.Selected;
            }
            if (selected is not { } r) return;
            _settings.Zone = new ZoneRect { X = r.X, Y = r.Y, Width = r.Width, Height = r.Height, ScreenWidth = screen.Width, ScreenHeight = screen.Height };
            _settings.Save();

            using var crop = frame.Clone(r, frame.PixelFormat);
            var result = await Reader.ReadImagesAsync(new[] { crop }, Plausible);
            if (result.Value == null)
            {
                result.Preview?.Dispose();
                _overlay.ShowMessage("Zone enregistrée",
                    new[] { "Aucun nombre lu sur cette image : normal si la signature n’était pas affichée.", "Sinon, ciblez à nouveau avec un rectangle plus serré." },
                    null, ResultKind.Info, _settings);
                Toast("Zone enregistrée.", "success");
                PushState();
            }
            else Publish(result, "Zone enregistrée");
        }
        catch (Exception ex)
        {
            _overlay.ShowMessage("Ciblage impossible", new[] { ex.Message }, null, ResultKind.Warn, _settings);
        }
        finally
        {
            _busy = false;
        }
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

    private void Quit()
    {
        _window.Quitting = true;
        ExitThread();
    }

    protected override void ExitThreadCore()
    {
        _window.Quitting = true;
        _tray.Visible = false;
        _tray.Dispose();
        _hotkeys.Dispose();
        _log.Dispose();
        _refresh.Dispose();
        _updateTimer.Dispose();
        _authTimer.Dispose();
        _overlay.Dispose();
        _window.Dispose();
        base.ExitThreadCore();
    }
}
