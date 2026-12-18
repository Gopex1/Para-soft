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
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x11;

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
    private readonly Font _bodyBold = new("Segoe UI Semibold", 14f, FontStyle.Bold);
    private Color _bar = Accent;
    private Bitmap? _image;      // image de la ressource (non possédée : vient du cache)
    private const int ImageSize = 72;

    // Animation « analyse en cours » pendant la lecture
    private readonly System.Windows.Forms.Timer _anim = new() { Interval = 30 };
    private readonly System.Diagnostics.Stopwatch _clock = new();
    private bool _working;
    private string _workTitle = "", _workSub = "";

    public OverlayForm()
    {
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Background;
        Opacity = 0.93;
        DoubleBuffered = true;
        _hide.Tick += (_, _) => { _hide.Stop(); StopWorking(); Hide(); };
        _anim.Tick += (_, _) => Invalidate();
    }

    /// <summary>
    /// Le bandeau reste visible dans les partages d'écran (Discord, OBS) ; il n'est masqué que
    /// pendant les captures du programme, s'il passe sur la zone lue.
    /// </summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Reader.Shield(Handle);
    }

    /// <summary>Animation affichée dès l'appui sur la touche, jusqu'au résultat.</summary>
    public void ShowWorking(string title, string subtitle, Settings settings)
    {
        _hide.Stop();
        _lines.Clear();
        _working = true;
        _image = null;
        _workTitle = title;
        _workSub = subtitle;
        _bar = Accent;
        const int w = 420, h = 92;
        var screen = GameScreen.Bounds();
        Bounds = new Rectangle(screen.X + (screen.Width - w) / 2, OverlayY(screen, h, settings), w, h);
        _clock.Restart();
        _anim.Start();
        Invalidate();
        if (!Visible) Show();
        SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
        // Sécurité : jamais plus de 20 s
        _hide.Interval = 20000;
        _hide.Start();
    }

    private void StopWorking()
    {
        _working = false;
        _anim.Stop();
        _clock.Stop();
    }

    private static int OverlayY(Rectangle screen, int h, Settings settings) => settings.OverlayPosition switch
    {
        "middle" => screen.Y + (int)(screen.Height * 0.58),
        "bottom" => screen.Bottom - h - (int)(screen.Height * 0.16),
        _ => screen.Y + (int)(screen.Height * 0.08)
    };

    public new void Hide()
    {
        StopWorking();
        base.Hide();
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

    public void ShowResult(ResultView r, Settings settings, Bitmap? image = null) => ShowMessage(r.Title, r.Lines, r.Note, r.Kind, settings, image);

    public void ShowMessage(string title, IEnumerable<string>? lines, string? note, ResultKind kind, Settings settings, Bitmap? image = null)
    {
        StopWorking();
        _lines.Clear();
        _image = image;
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
        var pad = _image != null ? ImageSize + 16 : 0;
        var w = (int)Math.Min(Math.Max(width + 44 + pad, 300), 900);
        var h = Math.Max((int)height + 14, _image != null ? ImageSize + 24 : 0);

        var screen = GameScreen.Bounds();
        Bounds = new Rectangle(screen.X + (screen.Width - w) / 2, OverlayY(screen, h, settings), w, h);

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
        if (_working) { PaintWorking(g); return; }
        using (var bar = new SolidBrush(_bar)) g.FillRectangle(bar, 0, 0, 5, Height);
        using (var border = new Pen(Color.FromArgb(60, 255, 255, 255))) g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        float y = 10;
        var x = 22f;
        if (_image != null)
        {
            var box = new Rectangle(20, (Height - ImageSize) / 2, ImageSize, ImageSize);
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            g.DrawImage(_image, box);
            using var frame = new Pen(Color.FromArgb(70, 255, 255, 255));
            g.DrawRectangle(frame, box);
            x = 20 + ImageSize + 16;
        }
        foreach (var (text, font, color) in _lines)
        {
            using var brush = new SolidBrush(color);
            g.DrawString(text, font, brush, x, y);
            y += g.MeasureString(text, font).Height + 2;
        }
    }

    /// <summary>Radar qui tourne, points qui défilent, barre de balayage.</summary>
    private void PaintWorking(Graphics g)
    {
        var t = _clock.Elapsed.TotalSeconds;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

        // Barre gauche qui pulse
        var pulse = (int)(150 + 105 * (0.5 + 0.5 * Math.Sin(t * 6)));
        using (var bar = new SolidBrush(Color.FromArgb(pulse, Accent))) g.FillRectangle(bar, 0, 0, 5, Height);
        using (var border = new Pen(Color.FromArgb(60, 255, 255, 255))) g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);

        // Radar : cercles + faisceau qui tourne
        var c = new PointF(52, Height / 2f - 4);
        const float r = 24;
        using (var ring = new Pen(Color.FromArgb(70, Accent), 1.2f))
        {
            g.DrawEllipse(ring, c.X - r, c.Y - r, 2 * r, 2 * r);
            g.DrawEllipse(ring, c.X - r * 0.55f, c.Y - r * 0.55f, r * 1.1f, r * 1.1f);
        }
        var angle = (float)(t * 300 % 360);
        for (var i = 0; i < 12; i++)
        {
            using var sweep = new SolidBrush(Color.FromArgb(150 - i * 12, Accent));
            g.FillPie(sweep, c.X - r, c.Y - r, 2 * r, 2 * r, angle - (i + 1) * 5, 5);
        }
        using (var dot = new SolidBrush(Color.White)) g.FillEllipse(dot, c.X - 2.5f, c.Y - 2.5f, 5, 5);

        // Textes
        var dots = new string('.', 1 + (int)(t * 3) % 3);
        using (var white = new SolidBrush(Color.White)) g.DrawString(_workTitle + dots, _bodyBold, white, 92, 16);
        using (var muted = new SolidBrush(Muted)) g.DrawString(_workSub, _small, muted, 93, 42);

        // Barre de balayage (aller-retour)
        var trackX = 93f; var trackW = Width - trackX - 22; var trackY = Height - 18f;
        using (var track = new SolidBrush(Color.FromArgb(40, 255, 255, 255))) g.FillRectangle(track, trackX, trackY, trackW, 3);
        var p = (float)(0.5 - 0.5 * Math.Cos(t * 2.6));
        var segW = trackW * 0.28f;
        var segX = trackX + p * (trackW - segW);
        using (var seg = new System.Drawing.Drawing2D.LinearGradientBrush(new RectangleF(segX - 1, trackY, segW + 2, 3),
                   Color.FromArgb(0, Accent), Accent, 0f))
        {
            var blend = new System.Drawing.Drawing2D.Blend { Factors = new[] { 0f, 1f, 0f }, Positions = new[] { 0f, 0.5f, 1f } };
            seg.Blend = blend;
            g.FillRectangle(seg, segX, trackY, segW, 3);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _anim.Dispose();
            _bodyBold.Dispose();
            _hide.Dispose();
            _title.Dispose();
            _body.Dispose();
            _small.Dispose();
        }
        base.Dispose(disposing);
    }
}
