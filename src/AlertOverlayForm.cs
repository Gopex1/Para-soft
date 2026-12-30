using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace ParallaxSignature;

/// <summary>Une alerte à afficher par-dessus le jeu (SOS, marqueur, ordre de raid, message d'officier).</summary>
public sealed record AlertView(string Id, string Kind, string Title, string? Line1, string? Line2, bool Danger, DateTime At, int Seconds);

/// <summary>
/// Pile d'alertes en haut à droite de l'écran du jeu (3 au plus).
/// Comme le bandeau de lecture : ne prend jamais le focus, laisse passer les clics, n'envoie rien au jeu.
/// </summary>
public sealed class AlertOverlayForm : Form
{
    private const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private static readonly Color Back = Color.FromArgb(14, 15, 18);
    private static readonly Color Key = Color.FromArgb(1, 2, 3);   // couleur rendue transparente autour des cartes
    private static readonly Color Muted = Color.FromArgb(170, 174, 182);
    private static readonly Color Dim = Color.FromArgb(133, 138, 145);

    private const int CardW = 470, CardH = 104, Gap = 10, MaxCards = 3;
    private readonly List<AlertView> _items = new();
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 500 };
    private readonly Font _title = new("Segoe UI Semibold", 14.5f, FontStyle.Bold);
    private readonly Font _body = new("Segoe UI", 10.5f);
    private readonly Font _small = new("Segoe UI", 8.5f);
    private readonly Font _icon = new("Segoe UI Symbol", 15f, FontStyle.Bold);
    private readonly Font _iconText = new("Segoe UI", 11f, FontStyle.Bold);

    public AlertOverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Key;
        TransparencyKey = Key;
        DoubleBuffered = true;
        _tick.Tick += (_, _) => Prune();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Reader.Shield(Handle);   // jamais dans les captures de lecture du programme
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WS_EX_TOPMOST | WS_EX_TRANSPARENT | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
            return cp;
        }
    }

    public void Add(AlertView a)
    {
        _items.RemoveAll(x => x.Id == a.Id);
        _items.Insert(0, a);
        // Un SOS reste toujours visible : on retire d'abord les alertes moins importantes
        while (_items.Count > MaxCards)
        {
            var drop = _items.LastOrDefault(x => x.Kind != "sos") ?? _items[^1];
            _items.Remove(drop);
        }
        Layout_();
        _tick.Start();
    }

    public void Remove(string id)
    {
        if (_items.RemoveAll(x => x.Id == id) == 0) return;
        Layout_();
    }

    private void Prune()
    {
        var now = DateTime.UtcNow;
        var n = _items.RemoveAll(x => (now - x.At).TotalSeconds > x.Seconds || (now - x.At).TotalSeconds < -5 || (now - x.At).TotalSeconds > 120);
        if (_items.Count == 0) { _tick.Stop(); Hide(); return; }
        if (n > 0) Layout_(); else Invalidate();
    }

    private void Layout_()
    {
        if (_items.Count == 0) { Hide(); return; }
        var screen = GameScreen.Bounds();
        var h = _items.Count * CardH + (_items.Count - 1) * Gap;
        Bounds = new Rectangle(screen.Right - CardW - (int)(screen.Width * 0.02), screen.Y + (int)(screen.Height * 0.12), CardW, h);
        Invalidate();
        if (!Visible) Show();
        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
    }

    private static (Color c, string glyph, bool text) Style(string kind) => kind switch
    {
        "sos" => (Color.FromArgb(229, 9, 20), "SOS", true),
        "appel" => (Color.FromArgb(185, 140, 255), "?", true),
        "ordre" => (Color.FromArgb(50, 139, 255), "⚑", false),
        "message" => (Color.FromArgb(50, 139, 255), "✉", false),
        "cible" => (Color.FromArgb(245, 165, 36), "◎", false),
        "soins" => (Color.FromArgb(74, 222, 128), "✚", false),
        "memoire" => (Color.FromArgb(255, 107, 90), "!", true),
        _ => (Color.FromArgb(111, 177, 255), "➜", false)
    };

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        var y = 0;
        foreach (var a in _items)
        {
            var (c, glyph, isText) = Style(a.Kind);
            var card = new Rectangle(0, y, CardW - 1, CardH - 1);
            using (var path = Round(card, 8))
            using (var back = new SolidBrush(Color.FromArgb(240, Back)))
                g.FillPath(back, path);
            using (var bar = new SolidBrush(c)) g.FillRectangle(bar, 0, y + 6, 5, CardH - 12);
            // Pastille
            var circle = new Rectangle(18, y + (CardH - 50) / 2, 50, 50);
            using (var fill = new SolidBrush(Color.FromArgb(40, c))) g.FillEllipse(fill, circle);
            using (var pen = new Pen(c, 2f)) g.DrawEllipse(pen, circle);
            using (var gb = new SolidBrush(c))
            {
                var f = isText ? _iconText : _icon;
                var sz = g.MeasureString(glyph, f);
                g.DrawString(glyph, f, gb, circle.X + (circle.Width - sz.Width) / 2 + 1, circle.Y + (circle.Height - sz.Height) / 2 + 1);
            }
            // Textes
            var x = 84f;
            var maxW = CardW - x - 14;
            using var white = new SolidBrush(Color.White);
            using var muted = new SolidBrush(Muted);
            using var dim = new SolidBrush(Dim);
            using var red = new SolidBrush(Color.FromArgb(255, 80, 86));
            var fmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
            g.DrawString(a.Title, _title, white, new RectangleF(x, y + 10, maxW, 26), fmt);
            if (!string.IsNullOrWhiteSpace(a.Line1)) g.DrawString(a.Line1, _body, muted, new RectangleF(x, y + 38, maxW, 20), fmt);
            if (!string.IsNullOrWhiteSpace(a.Line2)) g.DrawString(a.Line2, _body, a.Danger ? red : muted, new RectangleF(x, y + 58, maxW, 20), fmt);
            var age = Math.Max(0, (int)(DateTime.UtcNow - a.At).TotalSeconds);
            g.DrawString(age < 60 ? $"il y a {age} s" : $"il y a {age / 60} min", _small, dim, x, y + CardH - 22);
            y += CardH + Gap;
        }
    }

    private static GraphicsPath Round(Rectangle r, int radius)
    {
        var p = new GraphicsPath();
        var d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { _tick.Dispose(); _title.Dispose(); _body.Dispose(); _small.Dispose(); _icon.Dispose(); _iconText.Dispose(); }
        base.Dispose(disposing);
    }
}
