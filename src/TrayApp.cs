using System.Globalization;

namespace ParallaxSignature;

/// <summary>Programme principal : icône près de l'horloge, touches, lecture, bandeau.</summary>
public sealed class TrayApp : ApplicationContext
{
    private const string SiteUrl = "https://parallax-solutions.org/espace/minage.html";
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    private readonly Settings _settings = Settings.Load();
    private readonly NotifyIcon _tray = new();
    private readonly HotkeyWindow _hotkeys = new();
    private readonly OverlayForm _overlay = new();
    private readonly LogWatcher _log = new();
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 6 * 60 * 60 * 1000 };
    private ToolStripMenuItem _systemMenu = new("Système où vous êtes");
    private ToolStripMenuItem _readItem = new();
    private ToolStripMenuItem _zoneItem = new();
    private bool _busy;

    public TrayApp()
    {
        _ = _overlay.Handle; // crée la fenêtre du bandeau tout de suite (affichage instantané ensuite)

        SignatureData.LoadLocal();
        _ = RefreshDataAsync(false);
        _refresh.Tick += (_, _) => _ = RefreshDataAsync(false);
        _refresh.Start();

        _tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
        _tray.Text = "Parallax Signature";
        _tray.Visible = true;
        _tray.DoubleClick += (_, _) => OpenSettings();
        BuildMenu();

        _hotkeys.Pressed += id =>
        {
            if (id == HotkeyWindow.ReadId) _ = ReadNowAsync();
            else if (id == HotkeyWindow.ZoneId) _ = TargetZoneAsync();
        };
        RegisterHotkeys();

        _log.RefineryCompleted += msg =>
            _tray.ShowBalloonTip(8000, "Raffinage terminé", msg, ToolTipIcon.Info);
        StartLogWatcher();

        if (!Reader.Available)
            _tray.ShowBalloonTip(10000, "Lecteur de texte Windows indisponible",
                "Ajoutez la langue « English (United States) » dans Paramètres Windows > Heure et langue, puis relancez.", ToolTipIcon.Warning);
        else if (_settings.Zone == null)
            _tray.ShowBalloonTip(10000, "Parallax Signature est prêt",
                $"En jeu, appuyez sur {Settings.KeyLabel(_settings.ZoneKey, _settings.ZoneModifiers)} pour cibler la zone du nombre, puis sur {Settings.KeyLabel(_settings.ReadKey, _settings.ReadModifiers)} pour lire une signature.", ToolTipIcon.Info);
    }

    /* ------------------------------------------------------------------ menu */
    private void BuildMenu()
    {
        var menu = new ContextMenuStrip();
        _readItem = new ToolStripMenuItem("", null, (_, _) => _ = ReadNowAsync());
        _zoneItem = new ToolStripMenuItem("", null, (_, _) => _ = TargetZoneAsync());
        _systemMenu = new ToolStripMenuItem("Système où vous êtes");
        menu.Items.Add(new ToolStripMenuItem("Parallax Signature") { Enabled = false });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_readItem);
        menu.Items.Add(_zoneItem);
        menu.Items.Add(_systemMenu);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Paramètres…", null, (_, _) => OpenSettings()));
        menu.Items.Add(new ToolStripMenuItem("Mettre à jour les signatures", null, (_, _) => _ = RefreshDataAsync(true)));
        menu.Items.Add(new ToolStripMenuItem("Ouvrir la page minage du site", null, (_, _) => OpenUrl(SiteUrl)));
        menu.Items.Add(new ToolStripMenuItem("À propos", null, (_, _) => About()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("Quitter", null, (_, _) => ExitThread()));
        menu.Opening += (_, _) => RefreshMenu();
        _tray.ContextMenuStrip = menu;
        RefreshMenu();
    }

    private void RefreshMenu()
    {
        _readItem.Text = $"Lire la signature ({Settings.KeyLabel(_settings.ReadKey, _settings.ReadModifiers)})";
        _zoneItem.Text = $"Cibler la zone ({Settings.KeyLabel(_settings.ZoneKey, _settings.ZoneModifiers)})";
        _systemMenu.DropDownItems.Clear();
        foreach (var sys in new[] { "" }.Concat(Systems()))
        {
            var item = new ToolStripMenuItem(sys == "" ? "Tous les systèmes" : sys) { Checked = _settings.StarSystem == sys };
            item.Click += (_, _) => { _settings.StarSystem = sys; _settings.Save(); };
            _systemMenu.DropDownItems.Add(item);
        }
    }

    private static IEnumerable<string> Systems() =>
        SignatureData.Current.SelectMany(o => o.Systems ?? Array.Empty<string>()).Distinct().OrderBy(s => s);

    private void RegisterHotkeys()
    {
        var problems = new List<string>();
        if (!_hotkeys.Register(HotkeyWindow.ReadId, _settings.ReadModifiers, _settings.ReadKey))
            problems.Add(Settings.KeyLabel(_settings.ReadKey, _settings.ReadModifiers));
        if (!_hotkeys.Register(HotkeyWindow.ZoneId, _settings.ZoneModifiers, _settings.ZoneKey))
            problems.Add(Settings.KeyLabel(_settings.ZoneKey, _settings.ZoneModifiers));
        if (problems.Count > 0)
            _tray.ShowBalloonTip(8000, "Touche déjà utilisée",
                $"{string.Join(", ", problems)} est déjà pris par un autre programme. Choisissez une autre touche dans Paramètres.", ToolTipIcon.Warning);
    }

    private void StartLogWatcher()
    {
        if (!_settings.RefineryAlerts) { _log.Stop(); return; }
        _log.Start(LogWatcher.FindGameLog(_settings.GameLogPath));
    }

    private void OpenSettings()
    {
        using var form = new SettingsForm(_settings, Systems());
        if (form.ShowDialog() != DialogResult.OK) return;
        RegisterHotkeys();
        StartLogWatcher();
        RefreshMenu();
    }

    /* --------------------------------------------------------------- lecture */
    private async Task ReadNowAsync()
    {
        if (_busy) return;
        if (_settings.Zone == null)
        {
            Show("Zone non ciblée", $"Appuyez d’abord sur {Settings.KeyLabel(_settings.ZoneKey, _settings.ZoneModifiers)} pour indiquer où se trouve le nombre.", null, OverlayForm.Kind.Warn);
            return;
        }
        _busy = true;
        try
        {
            var screen = Screen.PrimaryScreen?.Bounds ?? Rectangle.Empty;
            var result = await Reader.ReadScreenAsync(_settings.Zone.ToScreen(screen), _settings.Diagnostic);
            result.Preview?.Dispose();
            ShowResult(result, null);
        }
        catch (Exception ex)
        {
            Show("Lecture impossible", ex.Message, null, OverlayForm.Kind.Warn);
        }
        finally
        {
            _busy = false;
        }
    }

    private void ShowResult(ReadResult result, string? prefix)
    {
        if (result.Value is not { } value)
        {
            Show(prefix ?? "Aucun nombre lu",
                "Vérifiez que la signature est affichée au-dessus de la boussole,\net que la zone ciblée l’entoure bien.", null, OverlayForm.Kind.Warn);
            return;
        }
        var unsure = result.Votes < 3 ? $"Lecture incertaine ({result.Votes}/{result.Tries} lectures d’accord) : vérifiez le nombre." : null;
        var d = Decoder.Decode(value, SignatureData.Current, _settings.StarSystem);
        var read = $"lu : {N(value)}";

        if (d.Exact.Count > 0)
        {
            var main = d.Exact[0];
            var lines = new List<string> { $"{N(main.Ore.Signature)} par rocher · {Sys(main.Ore)} · {read}" };
            foreach (var other in d.Exact.Skip(1).Take(2))
                lines.Add($"ou {other.Rocks} × {other.Ore.Name} ({Sys(other.Ore)}){(other.InSystem ? "" : " · pas dans votre système")}");
            var note = !main.InSystem ? "Ce minerai n’est pas dans le système choisi." : unsure;
            Show(Prefixed(prefix, $"{main.Rocks} × {main.Ore.Name}"), string.Join("\n", lines), note,
                main.InSystem && unsure == null ? OverlayForm.Kind.Good : OverlayForm.Kind.Warn);
            return;
        }
        if (d.Shared.Count > 0)
        {
            var s = d.Shared[0];
            Show(Prefixed(prefix, $"{(s.Type == "hand" ? "À pied" : "En véhicule")} : {s.Rocks} rocher{(s.Rocks > 1 ? "s" : "")}"),
                $"{string.Join(", ", s.Ores)}\nmême signature ({N(s.Signature)}) : minerai non identifiable · {read}", unsure, OverlayForm.Kind.Info);
            return;
        }
        if (d.Near.Count > 0)
        {
            var n = d.Near[0];
            Show(Prefixed(prefix, $"≈ {n.Rocks} × {n.Ore.Name} ?"), $"{read}, attendu {N(n.Expected ?? 0)} · {Sys(n.Ore)}",
                "Le nombre lu est proche mais pas exact : vérifiez-le.", OverlayForm.Kind.Warn);
            return;
        }
        Show(Prefixed(prefix, $"Lu : {N(value)}"), "Aucun minerai ne correspond à ce nombre.\nPlusieurs signaux mélangés, ou nombre mal lu ?", unsure, OverlayForm.Kind.Warn);
    }

    private static string Prefixed(string? prefix, string title) => prefix == null ? title : $"{prefix} · {title}";
    private static string N(int v) => v.ToString("N0", Fr);
    private static string Sys(OreSignature o) => o.Systems is { Length: > 0 } s ? string.Join(", ", s) : "—";

    private void Show(string title, string? body, string? note, OverlayForm.Kind kind) =>
        _overlay.ShowMessage(title, body, note, kind, _settings);

    /* ------------------------------------------------------- ciblage de zone */
    private async Task TargetZoneAsync()
    {
        if (_busy) return;
        _busy = true;
        try
        {
            var screen = Screen.PrimaryScreen?.Bounds ?? Rectangle.Empty;
            using var frame = Reader.Capture(screen);   // image figée, en mémoire
            Rectangle? selected;
            using (var selector = new ZoneSelectorForm(frame, screen))
            {
                selector.ShowDialog();
                selected = selector.Selected;
            }
            if (selected is not { } r) return;
            _settings.Zone = new ZoneRect
            {
                X = r.X, Y = r.Y, Width = r.Width, Height = r.Height,
                ScreenWidth = screen.Width, ScreenHeight = screen.Height
            };
            _settings.Save();

            // Essai immédiat sur l'image figée
            using var crop = frame.Clone(r, frame.PixelFormat);
            var result = await Reader.ReadImagesAsync(new[] { crop });
            result.Preview?.Dispose();
            if (result.Value == null)
                Show("Zone enregistrée", "Aucun nombre lu sur cette image : si la signature n’était pas affichée, c’est normal.\nSinon, ciblez à nouveau avec un rectangle plus serré.", null, OverlayForm.Kind.Info);
            else
                ShowResult(result, "Zone enregistrée");
        }
        catch (Exception ex)
        {
            Show("Ciblage impossible", ex.Message, null, OverlayForm.Kind.Warn);
        }
        finally
        {
            _busy = false;
        }
    }

    /* ---------------------------------------------------------------- divers */
    private async Task RefreshDataAsync(bool verbose)
    {
        var ok = await SignatureData.RefreshAsync();
        if (verbose)
            _tray.ShowBalloonTip(5000, ok ? "Signatures à jour" : "Mise à jour impossible",
                ok ? $"Données du jeu {SignatureData.GameVersion ?? ""} · {SignatureData.Current.Count} minerais."
                   : "Le site est injoignable. Les dernières signatures connues restent utilisées.",
                ok ? ToolTipIcon.Info : ToolTipIcon.Warning);
    }

    private static void OpenUrl(string url)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
        catch { /* pas de navigateur */ }
    }

    private void About()
    {
        var version = typeof(TrayApp).Assembly.GetName().Version?.ToString(3) ?? "";
        MessageBox.Show(
            $"Parallax Signature {version}\n\n" +
            "Outil de fan non officiel, sans lien avec Cloud Imperium Games ni Roberts Space Industries.\n\n" +
            "Il lit uniquement l’image affichée dans la zone que vous avez ciblée, quand vous appuyez sur la touche. " +
            "Aucune capture n’est enregistrée (sauf mode diagnostic). Il ne lit ni la mémoire du jeu ni le réseau.\n\n" +
            $"Signatures : données du jeu {SignatureData.GameVersion ?? "?"} (Star Citizen Wiki), " +
            $"mises à jour {(SignatureData.UpdatedAt is { } u ? "le " + u.ToString("g", Fr) : "depuis la copie intégrée")}.\n\n" +
            "Parallax Solutions",
            "À propos", MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    protected override void ExitThreadCore()
    {
        _tray.Visible = false;
        _tray.Dispose();
        _hotkeys.Dispose();
        _log.Dispose();
        _refresh.Dispose();
        _overlay.Dispose();
        base.ExitThreadCore();
    }
}
