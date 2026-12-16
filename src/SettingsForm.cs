namespace ParallaxSignature;

/// <summary>Champ qui enregistre une combinaison de touches.</summary>
public sealed class HotkeyBox : TextBox
{
    public int Key { get; private set; }
    public int Modifiers { get; private set; }

    public HotkeyBox(int key, int modifiers)
    {
        ReadOnly = true;
        BackColor = SystemColors.Window;
        Width = 200;
        Set(key, modifiers);
    }

    private void Set(int key, int modifiers)
    {
        Key = key;
        Modifiers = modifiers;
        Text = Settings.KeyLabel(key, modifiers);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        e.SuppressKeyPress = true;
        e.Handled = true;
        if (e.KeyCode is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin) return;
        var mods = (e.Control ? HotkeyWindow.MOD_CONTROL : 0) | (e.Alt ? HotkeyWindow.MOD_ALT : 0) | (e.Shift ? HotkeyWindow.MOD_SHIFT : 0);
        Set((int)e.KeyCode, mods);
    }
}

public sealed class SettingsForm : Form
{
    private readonly Settings _s;
    private readonly HotkeyBox _readKey;
    private readonly HotkeyBox _zoneKey;
    private readonly ComboBox _system = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    private readonly ComboBox _position = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 200 };
    private readonly NumericUpDown _seconds = new() { Minimum = 2, Maximum = 30, Width = 80 };
    private readonly CheckBox _refinery = new() { Text = "Me prévenir quand un raffinage est terminé (lecture du fichier Game.log)", AutoSize = true };
    private readonly TextBox _logPath = new() { Width = 360 };
    private readonly Label _logState = new() { AutoSize = true, ForeColor = Color.DimGray };
    private readonly CheckBox _diagnostic = new() { Text = "Mode diagnostic : garder les 40 dernières zones lues (pour comprendre une erreur)", AutoSize = true };

    private static readonly (string Value, string Label)[] Positions = { ("top", "En haut"), ("middle", "Sous le centre"), ("bottom", "En bas") };

    public SettingsForm(Settings settings, IEnumerable<string> systems)
    {
        _s = settings;
        Text = "Parallax Signature · Paramètres";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = new Font("Segoe UI", 9.5f);
        Padding = new Padding(16);

        _readKey = new HotkeyBox(settings.ReadKey, settings.ReadModifiers);
        _zoneKey = new HotkeyBox(settings.ZoneKey, settings.ZoneModifiers);

        _system.Items.Add("Tous les systèmes");
        foreach (var s in systems) _system.Items.Add(s);
        _system.SelectedItem = string.IsNullOrEmpty(settings.StarSystem) ? "Tous les systèmes" : settings.StarSystem;
        if (_system.SelectedIndex < 0) _system.SelectedIndex = 0;

        foreach (var p in Positions) _position.Items.Add(p.Label);
        _position.SelectedIndex = Math.Max(0, Array.FindIndex(Positions, p => p.Value == settings.OverlayPosition));
        _seconds.Value = Math.Clamp(settings.OverlaySeconds, 2, 30);

        _refinery.Checked = settings.RefineryAlerts;
        _logPath.Text = LogWatcher.FindGameLog(settings.GameLogPath) ?? settings.GameLogPath ?? "";
        _logPath.TextChanged += (_, _) => UpdateLogState();
        UpdateLogState();
        _diagnostic.Checked = settings.Diagnostic;

        var browse = new Button { Text = "Parcourir…", AutoSize = true };
        browse.Click += (_, _) =>
        {
            using var dlg = new OpenFileDialog { Filter = "Game.log|Game.log|Fichiers journal|*.log", Title = "Choisir le fichier Game.log (dossier StarCitizen\\LIVE)" };
            if (dlg.ShowDialog(this) == DialogResult.OK) _logPath.Text = dlg.FileName;
        };
        var openDiag = new Button { Text = "Ouvrir le dossier", AutoSize = true };
        openDiag.Click += (_, _) =>
        {
            Directory.CreateDirectory(Diagnostic.Folder);
            System.Diagnostics.Process.Start("explorer.exe", Diagnostic.Folder);
        };
        var clearDiag = new Button { Text = "Effacer les images", AutoSize = true };
        clearDiag.Click += (_, _) => { Diagnostic.Clear(); MessageBox.Show(this, "Images de diagnostic effacées.", Text); };

        var save = new Button { Text = "Enregistrer", AutoSize = true, DialogResult = DialogResult.OK };
        var cancel = new Button { Text = "Annuler", AutoSize = true, DialogResult = DialogResult.Cancel };
        save.Click += (_, _) => Apply();
        AcceptButton = save;
        CancelButton = cancel;

        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        void Row(string label, Control control)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 8, 12, 8) });
            grid.Controls.Add(control);
        }
        void Full(Control control)
        {
            grid.Controls.Add(control);
            grid.SetColumnSpan(control, 2);
        }
        Full(Title("Touches (cliquez dans la case puis appuyez sur la touche voulue)"));
        Row("Lire la signature", _readKey);
        Row("Cibler la zone", _zoneKey);
        Full(new Label { Text = "Choisissez des touches que Star Citizen n’utilise pas.", AutoSize = true, ForeColor = Color.DimGray });
        Full(Title("Affichage"));
        Row("Système où vous êtes", _system);
        Row("Position du bandeau", _position);
        Row("Durée d’affichage (s)", _seconds);
        Full(Title("Raffinage"));
        Full(_refinery);
        Full(Flow(_logPath, browse));
        Full(_logState);
        Full(Title("Diagnostic"));
        Full(_diagnostic);
        Full(Flow(openDiag, clearDiag));
        Full(Flow(save, cancel));
        Controls.Add(grid);
    }

    private static Label Title(string text) =>
        new() { Text = text, AutoSize = true, Font = new Font("Segoe UI Semibold", 10.5f), Margin = new Padding(0, 14, 0, 4) };

    private static FlowLayoutPanel Flow(params Control[] controls)
    {
        var f = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 4, 0, 4) };
        f.Controls.AddRange(controls);
        return f;
    }

    private void UpdateLogState()
    {
        var ok = File.Exists(_logPath.Text);
        _logState.Text = ok ? "Fichier trouvé." : "Fichier introuvable : indiquez le Game.log du dossier StarCitizen\\LIVE.";
        _logState.ForeColor = ok ? Color.SeaGreen : Color.DarkOrange;
    }

    private void Apply()
    {
        _s.ReadKey = _readKey.Key;
        _s.ReadModifiers = _readKey.Modifiers;
        _s.ZoneKey = _zoneKey.Key;
        _s.ZoneModifiers = _zoneKey.Modifiers;
        _s.StarSystem = _system.SelectedIndex <= 0 ? "" : _system.SelectedItem?.ToString() ?? "";
        _s.OverlayPosition = Positions[Math.Max(0, _position.SelectedIndex)].Value;
        _s.OverlaySeconds = (int)_seconds.Value;
        _s.RefineryAlerts = _refinery.Checked;
        _s.GameLogPath = string.IsNullOrWhiteSpace(_logPath.Text) ? null : _logPath.Text.Trim();
        _s.Diagnostic = _diagnostic.Checked;
        _s.Save();
    }
}
