using System.Globalization;
using System.Runtime.InteropServices;

namespace ParallaxSignature;

/// <summary>
/// Petite fenêtre posée à droite du panneau RESULTS du scanner : valeur du caillou une fois raffiné.
/// Elle laisse passer les clics, ne prend jamais le focus et n'apparaît pas dans les captures.
/// </summary>
public sealed class ValuePanelForm : Form
{
    private const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;
    [DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly Color Background = Color.FromArgb(14, 15, 18);
    private static readonly Color Accent = Color.FromArgb(229, 9, 20);
    private static readonly Color Gold = Color.FromArgb(245, 197, 66);
    private static readonly Color Muted = Color.FromArgb(150, 154, 162);

    private readonly Font _head = new("Segoe UI Semibold", 8.5f, FontStyle.Bold);
    private readonly Font _total = new("Segoe UI Semibold", 17f, FontStyle.Bold);
    private readonly Font _body = new("Segoe UI", 9.5f);
    private readonly Font _bodyBold = new("Segoe UI Semibold", 9.5f, FontStyle.Bold);
    private readonly Font _small = new("Segoe UI", 8f);
    private readonly System.Windows.Forms.Timer _hide = new();
    private RockValuation? _v;
    private bool _manual;

    public ValuePanelForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Background;
        Opacity = 0.92;
        DoubleBuffered = true;
        _hide.Tick += (_, _) => { _hide.Stop(); Hide(); };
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
        Reader.Shield(Handle);   // visible en partage d'écran, masquée seulement pendant nos captures
    }

    /// <summary>Affiche la valeur à droite de la zone (ou à gauche si l'écran manque de place).</summary>
    public void ShowValue(RockValuation v, Rectangle zone, Rectangle screen, bool manual)
    {
        _v = v;
        _manual = manual;
        var w = 280;
        var h = 92 + v.Lines.Count * 42 + (v.Reading.ScuEstimated ? 16 : 0);
        var x = zone.Right + 14;
        if (x + w > screen.Right - 8) x = Math.Max(screen.X + 8, zone.X - w - 14);
        var y = Math.Clamp(zone.Y, screen.Y + 8, screen.Bottom - h - 8);
        Bounds = new Rectangle(x, y, w, h);
        Invalidate();
        // Images pas encore téléchargées : on redessine quand elles arrivent
        foreach (var l in v.Lines.Where(l => l.Image != null && ImageCache.TryGet(l.Image) == null))
            _ = ImageCache.GetAsync(l.Image!).ContinueWith(_ => { try { BeginInvoke(new Action(Invalidate)); } catch { } });
        if (!Visible) Show();
        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        _hide.Stop();
        // Lecture à la touche : reste affiché 15 s. Lecture auto : caché quand le panneau disparaît.
        _hide.Interval = manual ? 15000 : 60000;
        _hide.Start();
    }

    public bool ShowingManual => Visible && _manual;

    /// <summary>Le panneau du jeu est toujours là : la valeur affichée (lecture auto) reste à l'écran.</summary>
    public void KeepAlive()
    {
        if (!Visible || _manual) return;
        _hide.Stop();
        _hide.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        if (_v == null) return;
        var g = e.Graphics;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        using var accent = new SolidBrush(Accent);
        using var white = new SolidBrush(Color.White);
        using var muted = new SolidBrush(Muted);
        using var gold = new SolidBrush(Gold);
        using var border = new Pen(Color.FromArgb(60, 255, 255, 255));
        g.FillRectangle(accent, 0, 0, 4, Height);
        g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);

        const int left = 16;
        g.DrawString("VALEUR RAFFINÉE", _head, muted, left, 10);
        var total = _v.Lines.Any(l => l.Value != null) ? $"≈ {_v.Total.ToString("N0", Fr)} aUEC" : "Prix inconnu";
        g.DrawString(total, _total, gold, left - 2, 24);
        g.DrawString($"{_v.Method} · {_v.YieldPct:0} %", _small, muted, left, 56);

        var y = 78;
        using var sep = new Pen(Color.FromArgb(40, 255, 255, 255));
        using var frame = new Pen(Color.FromArgb(70, 255, 255, 255));
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        foreach (var l in _v.Lines)
        {
            g.DrawLine(sep, left, y - 5, Width - 12, y - 5);
            // Image de la ressource (34 × 34)
            var img = ImageCache.TryGet(l.Image);
            var tx = left;
            if (img != null || l.Image != null)
            {
                var box = new Rectangle(left, y, 34, 34);
                using (var bgBox = new SolidBrush(Color.FromArgb(30, 255, 255, 255))) g.FillRectangle(bgBox, box);
                if (img != null) g.DrawImage(img, box);
                g.DrawRectangle(frame, box);
                tx = left + 42;
            }
            var name = l.Name + (l.Quality is int q ? $"  q{q}" : "");
            g.DrawString(name, _bodyBold, white, tx, y);
            var val = l.Value is double v ? $"{v.ToString("N0", Fr)} aUEC" : "—";
            var size = g.MeasureString(val, _body);
            g.DrawString(val, _body, white, Width - 12 - size.Width, y);
            var sub = $"{l.Scu.ToString("0.00", Fr)} SCU" + (l.Where != null ? $" · {l.Where}" : "");
            g.DrawString(sub, _small, muted, new RectangleF(tx, y + 17, Width - tx - 10, 14), new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap });
            y += 42;
        }
        if (_v.Reading.ScuEstimated)
            g.DrawString("Volume estimé depuis la masse", _small, muted, left, y - 2);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hide.Dispose();
            _head.Dispose(); _total.Dispose(); _body.Dispose(); _bodyBold.Dispose(); _small.Dispose();
        }
        base.Dispose(disposing);
    }
}
