using System.Runtime.InteropServices;

namespace ParallaxSignature;

/// <summary>
/// Affichage en jeu : les cartes de télémétrie choisies par le joueur, et les alertes.
/// Verrouillé : il laisse passer les clics, ne prend jamais le focus et n'apparaît pas dans nos captures.
/// Mode placement : il couvre l'écran du jeu (assombri) et chaque carte se déplace à la souris.
/// </summary>
public sealed class TelemetryPanelForm : Form
{
    private const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    private const int GWL_EXSTYLE = -20;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_FRAMECHANGED = 0x20;
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);

    private readonly Font _label = new("Segoe UI Semibold", 7f, FontStyle.Bold);
    private readonly Font _value = new("Segoe UI Semibold", 10f, FontStyle.Bold);
    private readonly Font _alert = new("Segoe UI Semibold", 9.5f, FontStyle.Bold);
    private readonly Font _banner = new("Segoe UI Semibold", 11f, FontStyle.Bold);
    private readonly Font _bannerSmall = new("Segoe UI", 9.5f);

    private static readonly Color Key = Color.FromArgb(1, 2, 3);   // couleur rendue transparente
    private List<(CardDef Def, CardValue Value)> _cards = new();
    private readonly Dictionary<string, Rectangle> _rects = new();  // position de chaque carte, en coordonnées de l'écran
    private Rectangle _alertRect;
    private Rectangle _screen;
    private string _style = "mini-fond";
    private string _corner = "bas-gauche";
    private float _scale = 1f;
    private string? _alertText;
    private bool _alertMajor;

    // Placement
    private Dictionary<string, PointF> _positions = new();          // positions libres (fractions de l'écran), par carte
    private string? _drag;
    private Point _dragOffset;
    private Rectangle _btnSave, _btnCancel, _btnReset;

    /// <summary>Vrai pendant le placement des cartes.</summary>
    public bool Editing { get; private set; }

    /// <summary>Fin du placement : positions à enregistrer (null = annulé).</summary>
    public event Action<Dictionary<string, PointF>?>? PlacementDone;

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
        Reader.Shield(Handle, zone => !Editing && (_rects.Values.Any(r => r.IntersectsWith(zone)) || (_alertText != null && _alertRect.IntersectsWith(zone))));
    }

    private void SetClickThrough(bool on)
    {
        var ex = (long)GetWindowLongPtr(Handle, GWL_EXSTYLE);
        ex = on ? ex | WS_EX_TRANSPARENT : ex & ~WS_EX_TRANSPARENT;
        SetWindowLongPtr(Handle, GWL_EXSTYLE, new IntPtr(ex | WS_EX_LAYERED));
        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    private bool Gauges => _style.StartsWith("jauge", StringComparison.Ordinal);
    private bool Filled => _style.EndsWith("fond", StringComparison.Ordinal);
    private int CellW => (int)((Gauges ? 92 : 152) * _scale);
    private int CellH => (int)((Gauges ? 104 : 46) * _scale);
    private int Gap => (int)(6 * _scale);
    private const int Columns = 4;

    /* ---------------------------------------------------------- placement */
    /// <summary>Déverrouille les cartes : elles se déplacent à la souris jusqu'à « Valider ».</summary>
    public void BeginPlacement(Dictionary<string, PointF> positions)
    {
        _positions = new Dictionary<string, PointF>(positions);
        Editing = true;
        if (!Visible) { Show(); }
        TransparencyKey = Color.Empty;
        BackColor = Color.FromArgb(8, 10, 14);
        Opacity = 0.82;   // le jeu reste visible derrière
        SetClickThrough(false);
        Invalidate();
    }

    private void EndPlacement(bool save)
    {
        if (!Editing) return;
        Editing = false;
        _drag = null;
        BackColor = Key;
        TransparencyKey = Key;
        SetClickThrough(true);
        var result = save ? new Dictionary<string, PointF>(_positions) : null;
        Hide();
        PlacementDone?.Invoke(result);
    }

    /// <summary>Validation ou annulation demandée depuis la fenêtre du programme.</summary>
    public void FinishPlacement(bool save) => EndPlacement(save);

    /// <summary>Affiche les cartes choisies (et l'alerte en cours).</summary>
    public void ShowCards(List<(CardDef Def, CardValue Value)> cards, string style, string corner, int scalePct, int opacityPct,
        Dictionary<string, PointF> positions, string? alert, bool major, Rectangle screen)
    {
        _cards = cards;
        _style = style;
        _scale = Math.Clamp(scalePct, 60, 200) / 100f;
        _screen = screen;
        if (!Editing) _positions = positions;
        _alertText = Editing ? null : alert;
        _alertMajor = major;
        _corner = corner;
        LayoutCards(corner);

        if (Editing)
        {
            if (Bounds != screen) Bounds = screen;
            Invalidate();
            if (!Visible) Show();
            return;
        }
        if (cards.Count == 0 && alert == null) { if (Visible) Hide(); return; }

        var all = _rects.Values.ToList();
        if (_alertText != null) all.Add(_alertRect);
        var bounds = all.Aggregate(Rectangle.Union);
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

    /// <summary>Calcule la place de chaque carte : position libre si le joueur l'a placée, sinon grille dans le coin choisi.</summary>
    private void LayoutCards(string corner)
    {
        _rects.Clear();
        const int margin = 30;
        var right = corner.EndsWith("droite", StringComparison.Ordinal);
        var top = corner.StartsWith("haut", StringComparison.Ordinal);
        var free = _cards.Where(c => _positions.ContainsKey(c.Def.Id)).ToList();
        var grid = _cards.Where(c => !_positions.ContainsKey(c.Def.Id)).ToList();

        foreach (var (def, _) in free)
        {
            var p = _positions[def.Id];
            var x = _screen.X + (int)(p.X * _screen.Width);
            var y = _screen.Y + (int)(p.Y * _screen.Height);
            x = Math.Clamp(x, _screen.Left, _screen.Right - CellW);
            y = Math.Clamp(y, _screen.Top, _screen.Bottom - CellH);
            _rects[def.Id] = new Rectangle(x, y, CellW, CellH);
        }

        var cols = Math.Min(Columns, Math.Max(1, grid.Count));
        var rows = (grid.Count + Columns - 1) / Columns;
        var gw = cols * CellW + (cols - 1) * Gap;
        var gh = rows * CellH + Math.Max(0, rows - 1) * Gap;
        var alertW = (int)(260 * _scale);
        var alertH = _alertText != null ? AlertHeight(_alertText, Math.Max(gw, alertW)) : 0;
        var blockW = Math.Max(gw, _alertText != null ? alertW : 0);
        var blockH = gh + (_alertText != null ? (gh > 0 ? Gap * 2 : 0) + alertH : 0);
        var bx = right ? _screen.Right - blockW - margin : _screen.Left + margin;
        var by = top ? _screen.Top + 120 : _screen.Bottom - blockH - 140;
        for (var i = 0; i < grid.Count; i++)
        {
            var c = i % Columns;
            var r = i / Columns;
            _rects[grid[i].Def.Id] = new Rectangle(bx + c * (CellW + Gap), by + r * (CellH + Gap), CellW, CellH);
        }
        _alertRect = new Rectangle(bx, by + gh + (gh > 0 ? Gap * 2 : 0), blockW, alertH);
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

    /* ---------------------------------------------------------- souris */
    private Rectangle Local(Rectangle screenRect) => new(screenRect.X - Bounds.X, screenRect.Y - Bounds.Y, screenRect.Width, screenRect.Height);

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (!Editing || e.Button != MouseButtons.Left) return;
        if (_btnSave.Contains(e.Location)) { EndPlacement(true); return; }
        if (_btnCancel.Contains(e.Location)) { EndPlacement(false); return; }
        if (_btnReset.Contains(e.Location)) { _positions.Clear(); LayoutCards(_corner); Invalidate(); return; }
        // La carte du dessus (dessinée en dernier) est prise en premier
        for (var i = _cards.Count - 1; i >= 0; i--)
        {
            var id = _cards[i].Def.Id;
            if (!_rects.TryGetValue(id, out var r)) continue;
            var lr = Local(r);
            if (!lr.Contains(e.Location)) continue;
            _drag = id;
            _dragOffset = new Point(e.X - lr.X, e.Y - lr.Y);
            Capture = true;
            return;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!Editing) return;
        Cursor = _drag != null || _cards.Any(c => _rects.TryGetValue(c.Def.Id, out var r) && Local(r).Contains(e.Location)) ? Cursors.SizeAll
            : _btnSave.Contains(e.Location) || _btnCancel.Contains(e.Location) || _btnReset.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        if (_drag == null) return;
        // Aimantation tous les 8 px pour aligner facilement
        var x = (e.X - _dragOffset.X + Bounds.X - _screen.X) / 8 * 8;
        var y = (e.Y - _dragOffset.Y + Bounds.Y - _screen.Y) / 8 * 8;
        x = Math.Clamp(x, 0, Math.Max(0, _screen.Width - CellW));
        y = Math.Clamp(y, 0, Math.Max(0, _screen.Height - CellH));
        _positions[_drag] = new PointF((float)x / _screen.Width, (float)y / _screen.Height);
        _rects[_drag] = new Rectangle(_screen.X + x, _screen.Y + y, CellW, CellH);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_drag == null) return;
        _drag = null;
        Capture = false;
    }

    /* ---------------------------------------------------------- dessin */
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Editing ? BackColor : Key);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        if (Editing) DrawBanner(g);
        foreach (var (def, val) in _cards)
        {
            if (!_rects.TryGetValue(def.Id, out var r)) continue;
            var lr = Local(r);
            if (Editing)
            {
                using var bg = new SolidBrush(Color.FromArgb(20, 24, 30));
                g.FillRectangle(bg, lr);
            }
            DrawCard(g, lr, def, val);
            if (Editing)
            {
                using var pen = new Pen(def.Id == _drag ? Color.FromArgb(229, 9, 20) : Color.FromArgb(150, 229, 9, 20), def.Id == _drag ? 2f : 1f)
                { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
                g.DrawRectangle(pen, lr.X, lr.Y, lr.Width - 1, lr.Height - 1);
            }
        }
        if (_alertText != null && !Editing)
        {
            var rect = Local(_alertRect);
            using (var bg = new SolidBrush(_alertMajor ? Color.FromArgb(229, 9, 20) : Color.FromArgb(200, 120, 20))) g.FillRectangle(bg, rect);
            using var white = new SolidBrush(Color.White);
            g.DrawString("⚠ " + _alertText, _alert, white, new RectangleF(rect.X + 14, rect.Y + 10, rect.Width - 28, rect.Height - 14));
        }
    }

    private void DrawBanner(Graphics g)
    {
        var w = Math.Min(760, Width - 40);
        var box = new Rectangle((Width - w) / 2, 40, w, 92);
        using (var bg = new SolidBrush(Color.FromArgb(16, 18, 22))) g.FillRectangle(bg, box);
        using (var accent = new SolidBrush(Color.FromArgb(229, 9, 20))) g.FillRectangle(accent, box.X, box.Y, 4, box.Height);
        using var white = new SolidBrush(Color.White);
        using var muted = new SolidBrush(Color.FromArgb(176, 179, 184));
        g.DrawString("Placement des cartes", _banner, white, box.X + 20, box.Y + 14);
        g.DrawString("Faites glisser chaque carte où vous voulez, puis cliquez sur Valider.", _bannerSmall, muted, box.X + 20, box.Y + 40);
        var bw = 110; var bh = 34; var by = box.Y + (box.Height - bh) / 2;
        _btnSave = new Rectangle(box.Right - 20 - bw, by, bw, bh);
        _btnCancel = new Rectangle(_btnSave.X - 10 - bw, by, bw, bh);
        _btnReset = new Rectangle(box.X + 20, box.Bottom - 26, 200, 20);
        DrawButton(g, _btnSave, "Valider", true);
        DrawButton(g, _btnCancel, "Annuler", false);
        using var link = new SolidBrush(Color.FromArgb(142, 192, 255));
        g.DrawString("Tout remettre dans le coin", _bannerSmall, link, _btnReset.X, _btnReset.Y);
    }

    private void DrawButton(Graphics g, Rectangle r, string text, bool primary)
    {
        using var bg = new SolidBrush(primary ? Color.FromArgb(229, 9, 20) : Color.FromArgb(40, 44, 50));
        using var path = Rounded(r, 6);
        g.FillPath(bg, path);
        using var white = new SolidBrush(Color.White);
        var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, _bannerSmall, white, r, center);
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
        if (disposing) { _label.Dispose(); _value.Dispose(); _alert.Dispose(); _banner.Dispose(); _bannerSmall.Dispose(); }
        base.Dispose(disposing);
    }
}

/// <summary>Alertes de la télémétrie : chacune sonne une fois, puis se réarme quand la valeur remonte.</summary>
public sealed class TelemetryAlerts
{
    private readonly HashSet<string> _fired = new();
    private readonly Dictionary<string, DateTime> _badSince = new();
    private (string Text, bool Major, DateTime Until)? _current;

    /// <summary>Alerte à afficher maintenant (8 s après son déclenchement), ou null.</summary>
    public (string Text, bool Major)? Current =>
        _current is { } c && DateTime.UtcNow < c.Until ? (c.Text, c.Major) : null;

    public void Reset() { _fired.Clear(); _badSince.Clear(); _current = null; }

    /// <summary>Évalue l'image ; renvoie vrai si une nouvelle alerte vient de se déclencher.</summary>
    public bool Evaluate(TelemetryFrame f)
    {
        if (f.GameState != 3) return false;   // seulement en jeu
        var fresh = false;
        var now = DateTime.UtcNow;
        void Check(string key, bool bad, bool recovered, string text, bool major)
        {
            // La valeur doit rester mauvaise 3 s d'affilée : pas d'alerte sur une valeur passagère (démarrage, coupure des moteurs)
            if (!bad) _badSince.Remove(key);
            else if (!_badSince.ContainsKey(key)) _badSince[key] = now;
            if (bad && now - _badSince[key] >= TimeSpan.FromSeconds(3) && _fired.Add(key)) { _current = (text, major, now.AddSeconds(8)); fresh = true; }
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
            // Moteurs coupés : le jeu donne 0 % d'hydrogène, ce n'est pas un réservoir vide
            var engines = f.Power.TryGetValue("moteurs", out var eng) && eng;
            if (engines)
                Check("hydrogene", f.Hydrogen < .15f, f.Hydrogen > .25f, $"Hydrogène bas : {Math.Round(f.Hydrogen * 100):0} %", false);
            else _badSince.Remove("hydrogene");
            // Moteur quantique coupé ou absent : pas d'alerte non plus
            if (f.QuantumFuel is float q && f.QtState is >= 2 and <= 5)
                Check("quantique", q < .1f, q > .2f, $"Carburant quantique bas : {Math.Round(q * 100):0} %", false);
            else _badSince.Remove("quantique");
        }
        return fresh;
    }
}
