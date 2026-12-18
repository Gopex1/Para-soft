using System.Runtime.InteropServices;

namespace ParallaxSignature;

/// <summary>
/// Mini-panneau en jeu (en bas à droite) : coque, boucliers, carburants, oxygène, et les alertes.
/// Il laisse passer les clics, ne prend jamais le focus et n'apparaît pas dans nos captures.
/// </summary>
public sealed class TelemetryPanelForm : Form
{
    private const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private static readonly Color Background = Color.FromArgb(10, 11, 13);
    private static readonly Color Good = Color.FromArgb(74, 222, 128);
    private static readonly Color Blue = Color.FromArgb(50, 139, 255);
    private static readonly Color Warn = Color.FromArgb(245, 165, 36);
    private static readonly Color Red = Color.FromArgb(229, 9, 20);
    private static readonly Color Muted = Color.FromArgb(150, 154, 162);

    private readonly Font _head = new("Segoe UI Semibold", 8f, FontStyle.Bold);
    private readonly Font _body = new("Segoe UI", 9f);
    private readonly Font _bold = new("Segoe UI Semibold", 9f, FontStyle.Bold);
    private readonly Font _alert = new("Segoe UI Semibold", 9.5f, FontStyle.Bold);

    private TelemetryFrame? _f;
    private bool _gauges;
    private string? _alertText;
    private bool _alertMajor;

    public TelemetryPanelForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Background;
        Opacity = 0.9;
        DoubleBuffered = true;
    }

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    protected override bool ShowWithoutActivation => true;

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Reader.Shield(Handle);
    }

    private readonly List<(string Label, float Value, Color Color)> _rows = new();

    /// <summary>Met à jour le panneau. gauges : jauges visibles ; alert : texte d'alerte ou null.</summary>
    public void ShowFrame(TelemetryFrame? f, bool gauges, string? alert, bool major, Rectangle screen)
    {
        _f = f;
        _gauges = gauges && f is { HasVehicle: true };
        _alertText = alert;
        _alertMajor = major;
        if (!_gauges && alert == null) { if (Visible) Hide(); return; }

        _rows.Clear();
        if (_gauges && f != null)
        {
            if (f.Hull is float h) _rows.Add(("Coque", h, h < .25f ? Red : h < .5f ? Warn : Good));
            if (f.ShieldLevel is float s) _rows.Add(("Boucliers", s, Blue));
            _rows.Add(("Hydrogène", f.Hydrogen, f.Hydrogen < .15f ? Warn : Good));
            if (f.QuantumFuel is float q) _rows.Add(("Quantique", q, q < .1f ? Warn : Good));
            if (f.OxygenCur is float o && f.OxygenMax is float om && om > 0) _rows.Add(("Oxygène", o / om, o / om < .25f ? Red : Good));
        }

        const int w = 250;
        var h2 = 0;
        if (_gauges) h2 += 34 + _rows.Count * 20 + 6;
        if (alert != null) h2 += (_gauges ? 8 : 0) + AlertHeight(alert, w);
        var x = screen.Right - w - 30;
        var y = screen.Bottom - h2 - 150;
        var bounds = new Rectangle(x, y, w, h2);
        if (Bounds != bounds) Bounds = bounds;
        Invalidate();
        if (!Visible)
        {
            Show();
            SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        }
    }

    private int AlertHeight(string text, int w)
    {
        using var g = CreateGraphics();
        var size = g.MeasureString(text, _alert, w - 28);
        return (int)size.Height + 20;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var white = new SolidBrush(Color.White);
        using var muted = new SolidBrush(Muted);
        using var border = new Pen(Color.FromArgb(60, 255, 255, 255));
        var y = 0;
        if (_gauges && _f != null)
        {
            var title = (string.IsNullOrWhiteSpace(_f.ShipName) ? _f.ShipKey ?? "Vaisseau" : _f.ShipName).ToUpperInvariant();
            g.DrawString(title, _head, muted, new RectangleF(14, 10, Width - 28, 16), new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
            y = 32;
            using var track = new SolidBrush(Color.FromArgb(42, 46, 51));
            foreach (var (label, value, color) in _rows)
            {
                var v = Math.Clamp(value, 0, 1);
                g.DrawString(label, _body, white, 14, y);
                var bar = new Rectangle(92, y + 6, Width - 92 - 52, 6);
                g.FillRectangle(track, bar);
                using (var fill = new SolidBrush(color)) g.FillRectangle(fill, bar.X, bar.Y, (int)(bar.Width * v), bar.Height);
                var pct = $"{Math.Round(v * 100):0} %";
                var size = g.MeasureString(pct, _bold);
                g.DrawString(pct, _bold, white, Width - 12 - size.Width, y);
                y += 20;
            }
            g.DrawRectangle(border, 0, 0, Width - 1, y + 5);
            y += 14;
        }
        if (_alertText != null)
        {
            var rect = new Rectangle(0, y, Width, Height - y);
            using (var bg = new SolidBrush(_alertMajor ? Red : Color.FromArgb(200, 120, 20))) g.FillRectangle(bg, rect);
            g.DrawString("⚠ " + _alertText, _alert, white, new RectangleF(14, y + 10, Width - 28, rect.Height - 14));
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _head.Dispose(); _body.Dispose(); _bold.Dispose(); _alert.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>Alertes de la télémétrie : chacune sonne une fois, puis se réarme quand la valeur remonte.</summary>
public sealed class TelemetryAlerts
{
    private readonly HashSet<string> _fired = new();
    private (string Text, bool Major, DateTime Until)? _current;

    /// <summary>Alerte à afficher maintenant (8 s après son déclenchement), ou null.</summary>
    public (string Text, bool Major)? Current =>
        _current is { } c && DateTime.UtcNow < c.Until ? (c.Text, c.Major) : null;

    public void Reset() { _fired.Clear(); _current = null; }

    /// <summary>Évalue l'image ; renvoie vrai si une nouvelle alerte vient de se déclencher.</summary>
    public bool Evaluate(TelemetryFrame f)
    {
        if (f.GameState != 3) return false;   // seulement en jeu
        var fresh = false;
        void Check(string key, bool bad, bool recovered, string text, bool major)
        {
            if (bad && _fired.Add(key)) { _current = (text, major, DateTime.UtcNow.AddSeconds(8)); fresh = true; }
            else if (recovered) _fired.Remove(key);
        }

        if (f.OxygenCur is float o && f.OxygenMax is float om && om > 0)
        {
            var r = o / om;
            Check("oxygene", r < .25f && !f.Breathable, r > .4f, $"Oxygène bas : {Math.Round(r * 100):0} %", true);
        }
        if (f.HealthCur is float hc && f.HealthMax is float hm && hm > 0)
        {
            var r = hc / hm;
            Check("sante", r < .3f, r > .5f, $"Santé basse : {Math.Round(r * 100):0} %", true);
        }
        if (f.HasVehicle && f.CrewRole == 1)
        {
            if (f.Hull is float h)
            {
                Check("coque50", h < .5f, h > .6f, $"Coque endommagée : {Math.Round(h * 100):0} %", false);
                Check("coque25", h < .25f, h > .35f, $"Coque critique : {Math.Round(h * 100):0} %", true);
            }
            var shieldsOn = f.Power.TryGetValue("generateurs_boucliers", out var on) && on;
            if (f.ShieldLevel is float s && shieldsOn)
                Check("boucliers", s < .05f, s > .3f, "Boucliers tombés", true);
            if (f.Hydrogen > 0 || f.Speed > 0)
                Check("hydrogene", f.Hydrogen < .15f, f.Hydrogen > .25f, $"Hydrogène bas : {Math.Round(f.Hydrogen * 100):0} %", false);
            if (f.QuantumFuel is float q)
                Check("quantique", q < .1f, q > .2f, $"Carburant quantique bas : {Math.Round(q * 100):0} %", false);
        }
        return fresh;
    }
}
