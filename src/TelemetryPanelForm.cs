using System.Runtime.InteropServices;

namespace ParallaxSignature;

/// <summary>
/// Affichage en jeu : les cartes de télémétrie choisies par le joueur, et les alertes.
/// Il laisse passer les clics, ne prend jamais le focus et n'apparaît pas dans nos captures.
/// </summary>
public sealed class TelemetryPanelForm : Form
{
    private const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private readonly Font _label = new("Segoe UI Semibold", 7f, FontStyle.Bold);
    private readonly Font _value = new("Segoe UI Semibold", 10f, FontStyle.Bold);
    private readonly Font _alert = new("Segoe UI Semibold", 9.5f, FontStyle.Bold);

    private static readonly Color Key = Color.FromArgb(1, 2, 3);   // couleur rendue transparente
    private List<(CardDef Def, CardValue Value)> _cards = new();
    private string _style = "mini-fond";
    private float _scale = 1f;
    private string? _alertText;
    private bool _alertMajor;

    public TelemetryPanelForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Key;
        TransparencyKey = Key;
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

    private bool Gauges => _style.StartsWith("jauge", StringComparison.Ordinal);
    private bool Filled => _style.EndsWith("fond", StringComparison.Ordinal);
    private int CellW => (int)((Gauges ? 92 : 152) * _scale);
    private int CellH => (int)((Gauges ? 104 : 46) * _scale);
    private int Gap => (int)(6 * _scale);
    private const int Columns = 4;

    /// <summary>Affiche les cartes choisies (et l'alerte en cours) dans un coin de l'écran du jeu.</summary>
    public void ShowCards(List<(CardDef Def, CardValue Value)> cards, string style, string corner, int scalePct, int opacityPct,
        string? alert, bool major, Rectangle screen)
    {
        _cards = cards;
        _style = style;
        _scale = Math.Clamp(scalePct, 60, 200) / 100f;
        _alertText = alert;
        _alertMajor = major;
        if (cards.Count == 0 && alert == null) { if (Visible) Hide(); return; }

        var cols = Math.Min(Columns, Math.Max(1, cards.Count));
        var rows = (cards.Count + Columns - 1) / Columns;
        var w = Math.Max(cols * CellW + (cols - 1) * Gap, alert != null ? (int)(260 * _scale) : 0);
        var h = rows * CellH + Math.Max(0, rows - 1) * Gap;
        if (alert != null) h += (h > 0 ? Gap * 2 : 0) + AlertHeight(alert, w);
        const int margin = 30;
        var x = corner.EndsWith("droite", StringComparison.Ordinal) ? screen.Right - w - margin : screen.Left + margin;
        var y = corner.StartsWith("haut", StringComparison.Ordinal) ? screen.Top + 120 : screen.Bottom - h - 140;
        var bounds = new Rectangle(x, y, w, h);
        if (Bounds != bounds) Bounds = bounds;
        var op = Math.Clamp(opacityPct, 30, 100) / 100.0;
        if (Math.Abs(Opacity - op) > 0.01) Opacity = op;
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
        var size = g.MeasureString("⚠ " + text, _alert, w - 28);
        return (int)size.Height + 20;
    }

    private static Color Hex(string key)
    {
        var hex = TelemetryCards.Colors.TryGetValue(key, out var c) ? c : "#C9CED6";
        return ColorTranslator.FromHtml(hex);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Key);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var y = 0;
        for (var i = 0; i < _cards.Count; i++)
        {
            var (def, val) = _cards[i];
            var col = i % Columns;
            var row = i / Columns;
            var rect = new Rectangle(col * (CellW + Gap), row * (CellH + Gap), CellW, CellH);
            DrawCard(g, rect, def, val);
            y = rect.Bottom;
        }
        if (_alertText != null)
        {
            if (_cards.Count > 0) y += Gap * 2;
            var rect = new Rectangle(0, y, Width, Height - y);
            using (var bg = new SolidBrush(_alertMajor ? Color.FromArgb(229, 9, 20) : Color.FromArgb(200, 120, 20))) g.FillRectangle(bg, rect);
            using var white = new SolidBrush(Color.White);
            g.DrawString("⚠ " + _alertText, _alert, white, new RectangleF(14, y + 10, Width - 28, rect.Height - 14));
        }
    }

    private void DrawCard(Graphics g, Rectangle r, CardDef def, CardValue v)
    {
        var color = Hex(v.Color ?? def.Color);
        if (Filled)
        {
            using var bg = new SolidBrush(Color.FromArgb(14, 17, 22));
            using var border = new Pen(Color.FromArgb(48, 54, 62));
            using var path = Rounded(r, (int)(8 * _scale));
            g.FillPath(bg, path);
            g.DrawPath(border, path);
        }
        using var white = new SolidBrush(Color.FromArgb(242, 243, 245));
        using var muted = new SolidBrush(Color.FromArgb(160, 166, 175));
        using var labelFont = new Font(_label.FontFamily, _label.Size * _scale, _label.Style);
        using var valueFont = new Font(_value.FontFamily, _value.Size * _scale, _value.Style);
        var nowrap = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        if (Gauges)
        {
            var center = new StringFormat(nowrap) { Alignment = StringAlignment.Center };
            g.DrawString(def.Label.ToUpperInvariant(), labelFont, muted, new RectangleF(r.X + 2, r.Y + 6 * _scale, r.Width - 4, 14 * _scale), center);
            var d = (int)(46 * _scale);
            var ring = new Rectangle(r.X + (r.Width - d) / 2, r.Y + (int)(24 * _scale), d, d);
            DrawRing(g, ring, v.Ratio, color, 135, 270, 4 * _scale);
            DrawIcon(g, def.Icon, ring, color, 0.5f);
            g.DrawString(v.Text, valueFont, white, new RectangleF(r.X + 2, ring.Bottom + 4 * _scale, r.Width - 4, 18 * _scale), center);
        }
        else
        {
            var d = (int)(32 * _scale);
            var ring = new Rectangle(r.X + (int)(8 * _scale), r.Y + (r.Height - d) / 2, d, d);
            DrawRing(g, ring, v.Ratio, color, -90, 360, 3 * _scale);
            DrawIcon(g, def.Icon, ring, color, 0.55f);
            var tx = ring.Right + 8 * _scale;
            g.DrawString(def.Label.ToUpperInvariant(), labelFont, muted, new RectangleF(tx, r.Y + 7 * _scale, r.Right - tx - 4, 13 * _scale), nowrap);
            g.DrawString(v.Text, valueFont, white, new RectangleF(tx, r.Y + 20 * _scale, r.Right - tx - 4, 20 * _scale), nowrap);
        }
    }

    private static void DrawRing(Graphics g, Rectangle r, float? ratio, Color color, float start, float span, float width)
    {
        var inset = (int)Math.Ceiling(width / 2);
        var rr = Rectangle.Inflate(r, -inset, -inset);
        using var track = new Pen(Color.FromArgb(42, 47, 54), width) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
        g.DrawArc(track, rr, start, span);
        if (ratio is float v && v > 0.005f)
        {
            using var pen = new Pen(color, width) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round };
            g.DrawArc(pen, rr, start, span * Math.Clamp(v, 0, 1));
        }
    }

    private static void DrawIcon(Graphics g, string icon, Rectangle ring, Color color, float size)
    {
        var path = TelemetryCards.IconPath(icon);
        if (path.PointCount == 0) return;
        var px = ring.Width * size;
        var state = g.Save();
        g.TranslateTransform(ring.X + (ring.Width - px) / 2, ring.Y + (ring.Height - px) / 2);
        g.ScaleTransform(px / 24f, px / 24f);
        using var pen = new Pen(color, 2f) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round, LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
        g.DrawPath(pen, path);
        g.Restore(state);
    }

    private static System.Drawing.Drawing2D.GraphicsPath Rounded(Rectangle r, int radius)
    {
        var p = new System.Drawing.Drawing2D.GraphicsPath();
        var d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d - 1, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d - 1, r.Bottom - d - 1, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d - 1, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _label.Dispose(); _value.Dispose(); _alert.Dispose(); }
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
