using System.Runtime.InteropServices;

namespace ParallaxSignature;

/// <summary>
/// Bandeau affiché par-dessus le jeu (mode fenêtré sans bordure) quelques secondes.
/// Il ne prend jamais le focus et laisse passer les clics : le jeu continue normalement.
/// </summary>
public sealed class OverlayForm : Form
{
    private const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40;

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private static readonly Color Background = Color.FromArgb(14, 15, 18);
    private static readonly Color Accent = Color.FromArgb(229, 9, 20);
    private static readonly Color Good = Color.FromArgb(74, 222, 128);
    private static readonly Color Warn = Color.FromArgb(245, 165, 36);
    private static readonly Color Muted = Color.FromArgb(170, 174, 182);

    private readonly System.Windows.Forms.Timer _hide = new();
    private readonly List<(string Text, Font Font, Color Color)> _lines = new();
    private readonly Font _title = new("Segoe UI Semibold", 20f, FontStyle.Bold);
    private readonly Font _body = new("Segoe UI", 11.5f);
    private readonly Font _small = new("Segoe UI", 9.5f);
    private Color _bar = Accent;

    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Background;
        Opacity = 0.93;
        DoubleBuffered = true;
        _hide.Tick += (_, _) => { _hide.Stop(); Hide(); };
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

    public void ShowResult(ResultView r, Settings settings) => ShowMessage(r.Title, r.Lines, r.Note, r.Kind, settings);

    public void ShowMessage(string title, IEnumerable<string>? lines, string? note, ResultKind kind, Settings settings)
    {
        _lines.Clear();
        _bar = kind switch { ResultKind.Good => Good, ResultKind.Warn => Warn, _ => Accent };
        _lines.Add((title, _title, Color.White));
        foreach (var l in lines ?? Enumerable.Empty<string>())
            if (!string.IsNullOrWhiteSpace(l)) _lines.Add((l, _body, Color.FromArgb(225, 227, 231)));
        if (!string.IsNullOrWhiteSpace(note)) _lines.Add((note, _small, kind == ResultKind.Warn ? Warn : Muted));

        // Taille selon le texte
        using var g = CreateGraphics();
        var width = 0f;
        var height = 18f;
        foreach (var (text, font, _) in _lines)
        {
            var size = g.MeasureString(text, font);
            width = Math.Max(width, size.Width);
            height += size.Height + 2;
        }
        var w = (int)Math.Min(Math.Max(width + 44, 300), 900);
        var h = (int)height + 14;

        var screen = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        var y = settings.OverlayPosition switch
        {
            "middle" => screen.Y + (int)(screen.Height * 0.58),
            "bottom" => screen.Bottom - h - (int)(screen.Height * 0.16),
            _ => screen.Y + (int)(screen.Height * 0.08)
        };
        Bounds = new Rectangle(screen.X + (screen.Width - w) / 2, y, w, h);

        Invalidate();
        if (!Visible) Show();
        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        _hide.Stop();
        _hide.Interval = Math.Max(2, settings.OverlaySeconds) * 1000;
        _hide.Start();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        using (var bar = new SolidBrush(_bar)) g.FillRectangle(bar, 0, 0, 5, Height);
        using (var border = new Pen(Color.FromArgb(60, 255, 255, 255))) g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        float y = 10;
        foreach (var (text, font, color) in _lines)
        {
            using var brush = new SolidBrush(color);
            g.DrawString(text, font, brush, 22, y);
            y += g.MeasureString(text, font).Height + 2;
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _hide.Dispose();
            _title.Dispose();
            _body.Dispose();
            _small.Dispose();
        }
        base.Dispose(disposing);
    }
}
