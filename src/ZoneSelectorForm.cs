namespace ParallaxSignature;

/// <summary>
/// Ciblage de la zone : l'écran est figé (image en mémoire), le joueur trace un
/// rectangle autour du nombre. Échap pour annuler.
/// </summary>
public sealed class ZoneSelectorForm : Form
{
    private readonly Bitmap _frame;
    private readonly Rectangle _screen;
    private Point? _from;
    private Rectangle _rect;
    private readonly Font _font = new("Segoe UI", 13f, FontStyle.Bold);
    private readonly Font _small = new("Segoe UI", 10.5f);

    /// <summary>Zone choisie, relative à l'écran (null si annulé).</summary>
    public Rectangle? Selected { get; private set; }
    public Bitmap Frame => _frame;

    public ZoneSelectorForm(Bitmap frame, Rectangle screen)
    {
        _frame = frame;
        _screen = screen;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = screen;
        TopMost = true;
        ShowInTaskbar = false;
        DoubleBuffered = true;
        KeyPreview = true;
        Cursor = Cursors.Cross;
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) { _from = e.Location; _rect = Rectangle.Empty; } };
        MouseMove += (_, e) =>
        {
            if (_from is not { } f) return;
            _rect = Rectangle.FromLTRB(Math.Min(f.X, e.X), Math.Min(f.Y, e.Y), Math.Max(f.X, e.X), Math.Max(f.Y, e.Y));
            Invalidate();
        };
        MouseUp += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || _from == null) return;
            _from = null;
            if (_rect.Width < 12 || _rect.Height < 8) { _rect = Rectangle.Empty; Invalidate(); return; }
            Selected = _rect;
            Close();
        };
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
        Focus();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.DrawImage(_frame, new Rectangle(0, 0, _screen.Width, _screen.Height));
        using (var dim = new SolidBrush(Color.FromArgb(120, 0, 0, 0)))
        {
            if (_rect.IsEmpty) g.FillRectangle(dim, ClientRectangle);
            else
            {
                using var region = new Region(ClientRectangle);
                region.Exclude(_rect);
                g.FillRegion(dim, region);
            }
        }
        if (!_rect.IsEmpty)
        {
            using var pen = new Pen(Color.FromArgb(229, 9, 20), 2);
            g.DrawRectangle(pen, _rect);
        }

        const string title = "Tracez un rectangle autour du nombre de la signature (icône de repère + nombre)";
        const string help = "Gardez une petite marge, environ la hauteur du nombre. Relâchez pour enregistrer · Échap pour annuler.";
        var size = g.MeasureString(title, _font);
        var box = new RectangleF((Width - size.Width) / 2 - 20, 24, size.Width + 40, 70);
        using (var bg = new SolidBrush(Color.FromArgb(225, 14, 15, 18))) g.FillRectangle(bg, box);
        using (var bar = new SolidBrush(Color.FromArgb(229, 9, 20))) g.FillRectangle(bar, box.X, box.Y, 5, box.Height);
        g.DrawString(title, _font, Brushes.White, box.X + 20, box.Y + 10);
        using var muted = new SolidBrush(Color.FromArgb(190, 194, 200));
        g.DrawString(help, _small, muted, box.X + 20, box.Y + 40);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _font.Dispose();
            _small.Dispose();
        }
        base.Dispose(disposing);
    }
}
