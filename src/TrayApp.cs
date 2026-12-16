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

    public TrayApp()
    {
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

        if (!_settings.StartMinimized) _window.Show();
        else if (_settings.Zone == null)
            _tray.ShowBalloonTip(8000, "Parallax Signature est prêt", "Double-cliquez sur l’icône pour ouvrir la fenêtre.", ToolTipIcon.Info);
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
            $"{Settings.KeyLabel(_settings.ReadKey, _settings.ReadModifiers)} fonctionne toujours en jeu. Double-cliquez sur l’icône pour rouvrir la fenêtre.", ToolTipIcon.Info);
    }

    /* ============================================================ interface */
    private void PushState()
    {
        var logPath = LogWatcher.FindGameLog(_settings.GameLogPath);
        _window.Post("state", new
        {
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
        _window.Hide();
        for (var i = seconds; i > 0; i--)
        {
            _overlay.ShowMessage($"{what} dans {i}…", new[] { "Affichez le jeu avec la signature visible." }, null, ResultKind.Info, _settings);
            await Task.Delay(1000);
        }
        _overlay.Hide();
        await Task.Delay(150);
        return true;
    }

    private async Task ReadAsync(int countdown)
    {
        if (_busy) return;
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
            var result = await Reader.ReadScreenAsync(_settings.Zone.ToScreen(screen), _settings.Diagnostic);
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
        if (_busy) return;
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
            var result = await Reader.ReadImagesAsync(new[] { crop });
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
        _overlay.Dispose();
        _window.Dispose();
        base.ExitThreadCore();
    }
}
