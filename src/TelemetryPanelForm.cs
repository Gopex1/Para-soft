using System.Runtime.InteropServices;

namespace ParallaxSignature;

/// <summary>
/// Affichage en jeu : les cartes de télémétrie choisies par le joueur, et les alertes.
/// Verrouillé : il laisse passer les clics, ne prend jamais le focus et n'apparaît pas dans nos captures.
/// Mode placement : il couvre l'écran du jeu (assombri) et chaque carte se déplace à la souris.
/// </summary>
/// <summary>Un membre de la corpo en jeu, pour la carte « Corpo en direct » (zones : niveau de blessure 1 grave … 3 légère ; null = inconnu).</summary>
/// <summary>Carte « Raid en cours » par-dessus le jeu : chrono, ordre en cours, équipages par vaisseau.</summary>
public sealed record OperationGroup(string Title, string Status, char Tone, float? Hull, float? Shield, List<CorpoMate> Members);
public sealed record OperationView(string Title, DateTime? StartedAt, DateTime? PausedAt, double PausedMs, bool Ended, string? Phase, string? Order, List<OperationGroup> Groups);

public sealed record CorpoMate(string Id, string Name, string What, string Where, float? Health, Dictionary<string, int>? Zones)
{
    /// <summary>État affiché en badge : 'p' à pied, 'v' en vol, 'q' en saut, 'f' sous le feu, 's' assis, 'e' EVA.</summary>
    public char State { get; init; } = 'p';
    public bool InShip { get; init; }
    public string? Holo { get; init; }          // hologramme du vaisseau (fichiers du jeu), ou null
    public float? Hull { get; init; }
    public float? Shield { get; init; }
}

/// <summary>Images des hologrammes de vaisseaux pour les cartes en jeu : préparées en arrière-plan, puis gardées à la bonne taille.</summary>
public static class MateHolos
{
    private static readonly Dictionary<string, Bitmap?> Ready = new();
    /// <summary>Augmente à chaque image prête : les cartes sont alors redessinées.</summary>
    public static int Version;
    private static readonly HashSet<string> Pending = new();
    private static readonly object Gate = new();
    /// <summary>Image prête (largeur w), ou null : elle est alors demandée en arrière-plan.</summary>
    public static Bitmap? Get(string id, int w)
    {
        var key = id + "|" + w;
        lock (Gate)
        {
            if (Ready.TryGetValue(key, out var b)) return b;
            if (!Pending.Add(key)) return null;
        }
        Task.Run(() =>
        {
            Bitmap? small = null;
            try
            {
                var png = HoloStore.Get(id + "_34");
                if (png != null)
                {
                    using var ms = new MemoryStream(png);
                    using var src = new Bitmap(ms);
                    var h = Math.Max(1, (int)Math.Round(src.Height * (w / (double)src.Width)));
                    small = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
                    using var g = Graphics.FromImage(small);
                    g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                    g.DrawImage(src, 0, 0, w, h);
                }
            }
            catch { small = null; }
            lock (Gate)
            {
                // Peu de vaisseaux différents à la fois : au-delà de 40 images, on repart de zéro
                if (Ready.Count > 40) { foreach (var x in Ready.Values) x?.Dispose(); Ready.Clear(); }
                Ready[key] = small; Pending.Remove(key);
                Version++;
            }
        });
        return null;
    }
}

public sealed class TelemetryPanelForm : Form
{
    /// <summary>Membres affichés par la carte « Corpo en direct » : une petite carte par joueur, chacune placée où l'on veut.</summary>
    public List<CorpoMate> CorpoMates { get; set; } = new();
    private const int CorpoMax = 16;
    /// <summary>Alerte casque clignotante (niveau d'oxygène), ou null.</summary>
    public float? HelmetWarning { get; set; }
    private Rectangle _helmetRect;

    /// <summary>Mode Raid : tous les membres dans une seule liste de cadres (pseudo, vie, blessures).</summary>
    public bool CorpoRaid { get; set; }
    /// <summary>Raid en cours (carte « operation ») ; null hors sortie.</summary>
    public OperationView? Operation { get; set; }
    private OperationView? OperationShown => Operation ?? (Editing ? new OperationView("Sortie (exemple)", DateTime.UtcNow.AddMinutes(-12), null, 0, false, "Trajet", "Regroupement — Seraphim Station",
        new List<OperationGroup> { new("Anvil Carrack", "sous le feu", 'r', .62f, .18f, new() { new("ex1", "Joueur 1", "", "", 1f, null), new("ex2", "Joueur 2", "", "", .46f, new() { ["leftArm"] = 2 }) }),
                                   new("Hors jeu", "", 'm', null, null, new() { new("ex3", "Joueur 3", "", "", null, null) }) }) : null);
    private int OpW => (int)(300 * _scale);
    private int OpMemberH => (int)(24 * _scale);
    private Size OperationSize()
    {
        var op = OperationShown;
        if (op == null) return Size.Empty;
        var s = _scale;
        var h = (int)(30 * s) + (op.Order != null ? (int)(20 * s) : 0);
        foreach (var g in op.Groups) h += (int)(20 * s) + (g.Hull != null ? (int)(14 * s) : 0) + g.Members.Count * (OpMemberH + (int)(3 * s));
        return new Size(OpW, h + (int)(8 * s));
    }
    public int CorpoRaidColumns { get; set; } = 2;
    private const int RaidMax = 24;
    private readonly Dictionary<string, CorpoMate> _mates = new();

    private const int WS_EX_TOPMOST = 0x8, WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_LAYERED = 0x80000, WS_EX_NOACTIVATE = 0x08000000;
    private const int GWL_EXSTYLE = -20;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10, SWP_SHOWWINDOW = 0x40, SWP_FRAMECHANGED = 0x20;
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value);
    // Fond des cartes semi-transparent : la fenêtre est dessinée avec une transparence par pixel (UpdateLayeredWindow)
    [StructLayout(LayoutKind.Sequential)] private struct PT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct SZ { public int W, H; }
    [StructLayout(LayoutKind.Sequential, Pack = 1)] private struct BLEND { public byte Op, Flags, Alpha, Format; }
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref PT pptDst, ref SZ psize, IntPtr hdcSrc, ref PT pptSrc, int crKey, ref BLEND pblend, int dwFlags);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER bmi, uint usage, out IntPtr bits, IntPtr section, uint offset);
    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, ClrUsed, ClrImportant;
    }

    // Image de la fenêtre gardée d'une fois sur l'autre (même taille) : pas de grosse image recréée 4 fois par seconde
    private IntPtr _dibDc, _dib, _dibOld;
    private Bitmap? _dibBmp;
    private int _dibW, _dibH;
    private bool EnsureDib(int w, int h)
    {
        if (_dibBmp != null && w == _dibW && h == _dibH) return true;
        FreeDib();
        var screenDc = GetDC(IntPtr.Zero);
        try
        {
            _dibDc = CreateCompatibleDC(screenDc);
            var bi = new BITMAPINFOHEADER { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };
            _dib = CreateDIBSection(_dibDc, ref bi, 0, out var bits, IntPtr.Zero, 0);
            if (_dib == IntPtr.Zero || bits == IntPtr.Zero) { FreeDib(); return false; }
            _dibOld = SelectObject(_dibDc, _dib);
            // Pixels « prémultipliés » : le format attendu par UpdateLayeredWindow
            _dibBmp = new Bitmap(w, h, w * 4, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, bits);
            _dibW = w; _dibH = h;
            return true;
        }
        finally { ReleaseDC(IntPtr.Zero, screenDc); }
    }
    private void FreeDib()
    {
        _dibBmp?.Dispose(); _dibBmp = null;
        if (_dibDc != IntPtr.Zero) { if (_dibOld != IntPtr.Zero) SelectObject(_dibDc, _dibOld); DeleteDC(_dibDc); }
        if (_dib != IntPtr.Zero) DeleteObject(_dib);
        _dibDc = _dib = _dibOld = IntPtr.Zero; _dibW = _dibH = 0;
    }
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (!Visible) FreeDib();   // fenêtre cachée (hors jeu) : la mémoire est rendue
    }
    private int _bgPct = 100;      // opacité du fond des cartes (100 = fond plein, comme avant)
    private bool _ulw;              // vrai quand la fenêtre est dessinée pixel par pixel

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
    private Color Bg(Color c) => _ulw ? Color.FromArgb((int)(c.A * _bgPct / 100f), c) : c;

    private void ResetLayered()
    {
        // Repart d'une fenêtre « layered » neuve (on ne peut pas mélanger les deux façons de la dessiner)
        var ex = (long)GetWindowLongPtr(Handle, GWL_EXSTYLE);
        SetWindowLongPtr(Handle, GWL_EXSTYLE, new IntPtr(ex & ~WS_EX_LAYERED));
        SetClickThrough(!Editing);
    }

    private void EnterUlw()
    {
        if (_ulw) return;
        TransparencyKey = Color.Empty;
        Opacity = 1.0;
        _ulw = true;
        ResetLayered();
    }

    private void ExitUlw(double op)
    {
        if (!_ulw) return;
        _ulw = false;
        ResetLayered();
        if (!Editing) { TransparencyKey = Key; Opacity = op; }
    }

    /// <summary>Dessine tout dans une image avec transparence, puis la pose sur l'écran.</summary>
    private void Present(double op)
    {
        if (Width <= 0 || Height <= 0) return;
        if (!EnsureDib(Width, Height)) { _bgPct = 100; ExitUlw(op); Invalidate(); return; }
        using (var g = Graphics.FromImage(_dibBmp!)) PaintAll(g, true);
        var screenDc = GetDC(IntPtr.Zero);
        var memDc = _dibDc;
        try
        {
            var size = new SZ { W = Width, H = Height };
            var src = new PT { X = 0, Y = 0 };
            var dst = new PT { X = Left, Y = Top };
            var blend = new BLEND { Op = 0, Flags = 0, Alpha = (byte)Math.Clamp(op * 255, 0, 255), Format = 1 };
            if (!UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, 2))
            {
                // Si Windows refuse, on revient au dessin habituel (fond plein)
                _bgPct = 100;
                ExitUlw(op);
                Invalidate();
            }
        }
        finally { ReleaseDC(IntPtr.Zero, screenDc); }
    }
    private int CellW => (int)((Gauges ? 92 : 152) * _scale);
    private int CellH => (int)((Gauges ? 104 : 46) * _scale);
    private int Gap => (int)(6 * _scale);
    private const int Columns = 4;

    private List<CorpoMate> MatesShown => CorpoMates.Count == 0 && Editing
        ? new List<CorpoMate> { new("exemple1", "Joueur 1", "À pied", "Lorville, Stanton", 1f, new()), new("exemple2", "Joueur 2", "Argo MOLE", "Pyro", .42f, null) { InShip = true, State = 'v', Hull = .7f, Shield = .4f }, new("exemple4", "Joueur 4", "À pied", "Levski, Nyx", .35f, new() { ["leftArm"] = 2, ["torso"] = 3 }), new("exemple3", "Joueur 3", "Drake Cutlass", "Nyx", .9f, null) }
        : CorpoMates;
    /// <summary>Taille des vignettes « Corpo en direct » (en %), indépendante de la taille des autres cartes.</summary>
    public int CorpoScale { get; set; } = 130;
    private float MateS => Math.Clamp(CorpoScale, 60, 250) / 100f;
    private int TileW => (int)(112 * MateS);
    private int TileH => (int)(150 * MateS);

    private int FrameW => (int)(196 * _scale);
    private int FrameH => (int)(32 * _scale);
    private int FrameGap => Math.Max(2, (int)(4 * _scale));
    private (int Cols, int Rows, int N) RaidGrid()
    {
        var n = Math.Min(MatesShown.Count, RaidMax);
        var cols = Math.Clamp(Math.Min(CorpoRaidColumns, Math.Max(1, n)), 1, 3);
        return (cols, Math.Max(1, (n + cols - 1) / cols), n);
    }

    private Size SizeOf(string id)
    {
        if (id == "corpo:op") return OperationSize();
        if (id == "corpo:raid")
        {
            var (cols, rows, _) = RaidGrid();
            return new Size(cols * FrameW + (cols - 1) * FrameGap, rows * FrameH + (rows - 1) * FrameGap);
        }
        return id.StartsWith("corpo:", StringComparison.Ordinal) ? new Size(TileW, TileH) : new Size((int)(CellW * WidthOf(id)), CellH);
    }

    // Largeur choisie pour une carte (1× à 3×), rangée avec les positions sous la clé « w:<carte> »
    private const string WidthKey = "w:";
    private float WidthOf(string id) => _positions.TryGetValue(WidthKey + id, out var w) ? Math.Clamp(w.X, 1f, 3f) : 1f;
    private string? _resize;
    private int _resizeStartX;
    private float _resizeStartW;
    private Rectangle GripRect(Rectangle lr) => new(lr.Right - (int)(9 * _scale), lr.Y + lr.Height / 2 - (int)(12 * _scale), (int)(9 * _scale), (int)(24 * _scale));
    private bool Resizable(string id) => !id.StartsWith("corpo:", StringComparison.Ordinal);

    /// <summary>La carte « Corpo en direct » devient une carte par membre en jeu (id « corpo:&lt;membre&gt; »).</summary>
    private List<(CardDef Def, CardValue Value)> Expand(List<(CardDef Def, CardValue Value)> cards)
    {
        _mates.Clear();
        // Carte « Raid en cours » : dessinée à part, seulement pendant une sortie
        var oi = cards.FindIndex(c => c.Def.Id == "operation");
        if (oi >= 0)
        {
            cards = new List<(CardDef Def, CardValue Value)>(cards);
            var oc = cards[oi];
            cards.RemoveAt(oi);
            if (OperationShown != null) cards.Insert(oi, (new CardDef("corpo:op", "corpo", "Corpo en direct", "Raid en cours", "team", "b", _ => null), oc.Value ?? new CardValue("", 1, null)));
        }
        var i = cards.FindIndex(c => c.Def.Id == "corpo");
        if (i < 0) return cards;
        var list = new List<(CardDef Def, CardValue Value)>(cards);
        var corpo = list[i];
        list.RemoveAt(i);
        if (CorpoRaid)
        {
            if (MatesShown.Count > 0) list.Insert(i, (new CardDef("corpo:raid", "corpo", "Corpo en direct", "Mode Raid", "team", "g", _ => null), corpo.Value));
            return list;
        }
        var mates = MatesShown.Take(CorpoMax).Select(m => (new CardDef("corpo:" + m.Id, "corpo", "Corpo en direct", m.Name, "team", "g", _ => null), corpo.Value)).ToList();
        foreach (var m in MatesShown.Take(CorpoMax)) _mates["corpo:" + m.Id] = m;
        list.InsertRange(i, mates);
        return list;
    }

    /* ---------------------------------------------------------- placement */
    /// <summary>Déverrouille les cartes : elles se déplacent à la souris jusqu'à « Valider ».</summary>
    public void BeginPlacement(Dictionary<string, PointF> positions)
    {
        _positions = new Dictionary<string, PointF>(positions);
        if (_ulw) { _ulw = false; ResetLayered(); }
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
        var result = save ? _positions.Where(p => !p.Key.StartsWith("corpo:exemple", StringComparison.Ordinal)).ToDictionary(p => p.Key, p => p.Value) : null;
        Hide();
        PlacementDone?.Invoke(result);
    }

    /// <summary>Validation ou annulation demandée depuis la fenêtre du programme.</summary>
    public void FinishPlacement(bool save) => EndPlacement(save);

    private string? _lastKey;
    /// <summary>
    /// Empreinte de ce qui est à l'écran. null = contenu qui bouge tout seul (alerte casque qui clignote, opération en cours
    /// avec son chronomètre) : on redessine à chaque fois.
    /// </summary>
    private string? ContentKey(Rectangle bounds, double op)
    {
        if (HelmetWarning != null || OperationShown != null) return null;
        var sb = new System.Text.StringBuilder(512);
        sb.Append(bounds).Append('|').Append(op).Append('|').Append(_style).Append('|').Append(_scale).Append('|').Append(_bgPct)
          .Append('|').Append(_alertText).Append(_alertMajor).Append('|').Append(CorpoScale).Append(CorpoRaid).Append('|').Append(MateHolos.Version);
        foreach (var (def, v) in _cards) sb.Append('¦').Append(def.Id).Append('=').Append(v.Text).Append(':').Append(v.Ratio).Append(v.Color);
        foreach (var (id, r) in _rects) sb.Append('¦').Append(id).Append(r);
        foreach (var m in CorpoMates)
        {
            sb.Append('¦').Append(m.Id).Append(m.Name).Append(m.What).Append(m.Where).Append(m.Health).Append(m.State).Append(m.Hull).Append(m.Shield).Append(m.Holo);
            if (m.Zones != null) foreach (var (z, t) in m.Zones) sb.Append(z).Append(t);
        }
        return sb.ToString();
    }

    /// <summary>Affiche les cartes choisies (et l'alerte en cours).</summary>
    public void ShowCards(List<(CardDef Def, CardValue Value)> cards, string style, string corner, int scalePct, int opacityPct,
        Dictionary<string, PointF> positions, string? alert, bool major, Rectangle screen, int cardBgPct = 100)
    {
        _bgPct = Math.Clamp(cardBgPct, 0, 100);
        _cards = Expand(cards);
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
            _lastKey = null;   // après le placement, la prochaine image est redessinée
            if (Bounds != screen) Bounds = screen;
            Invalidate();
            if (!Visible) Show();
            return;
        }
        if (_cards.Count == 0 && alert == null && HelmetWarning == null) { if (Visible) Hide(); return; }

        var all = _rects.Values.ToList();
        if (_alertText != null) all.Add(_alertRect);
        if (HelmetWarning != null)
        {
            var hw = (int)(460 * _scale); var hh = (int)(74 * _scale);
            _helmetRect = new Rectangle(_screen.X + (_screen.Width - hw) / 2, _screen.Y + (int)(_screen.Height * 0.16), hw, hh);
            all.Add(_helmetRect);
        }
        var bounds = all.Aggregate(Rectangle.Union);
        if (Bounds != bounds) Bounds = bounds;
        var op = Math.Clamp(opacityPct, 30, 100) / 100.0;
        // Rien n'a changé depuis l'image précédente : on ne redessine pas (la plupart du temps à pied ou en vol stable)
        var key = ContentKey(bounds, op);
        if (key != null && key == _lastKey && Visible) return;
        _lastKey = key;
        if (Filled && _bgPct < 100)
        {
            // Fond des cartes plus ou moins transparent : dessin pixel par pixel
            if (!Visible)
            {
                Show();
                SetWindowPos(Handle, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE | SWP_SHOWWINDOW);
            }
            EnterUlw();
            Present(op);
            return;
        }
        ExitUlw(op);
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
        var grid = _cards.Where(c => !_positions.ContainsKey(c.Def.Id) && !c.Def.Id.StartsWith("corpo:", StringComparison.Ordinal)).ToList();

        foreach (var (def, _) in free)
        {
            var p = _positions[def.Id];
            var sz = SizeOf(def.Id);
            var x = _screen.X + (int)(p.X * _screen.Width);
            var y = _screen.Y + (int)(p.Y * _screen.Height);
            x = Math.Clamp(x, _screen.Left, Math.Max(_screen.Left, _screen.Right - sz.Width));
            y = Math.Clamp(y, _screen.Top, Math.Max(_screen.Top, _screen.Bottom - sz.Height));
            _rects[def.Id] = new Rectangle(new Point(x, y), sz);
        }
        // Membres de la corpo pas encore placés : rangés en haut, du côté opposé aux autres cartes, 4 par ligne
        var mates = _cards.Where(c => c.Def.Id.StartsWith("corpo:", StringComparison.Ordinal) && !_positions.ContainsKey(c.Def.Id)).ToList();
        var opY = _screen.Top + 120;
        if (mates.Any(m => m.Def.Id == "corpo:raid"))
        {
            var rs = SizeOf("corpo:raid");
            _rects["corpo:raid"] = new Rectangle(new Point(right ? _screen.Left + margin : _screen.Right - margin - rs.Width, _screen.Top + 120), rs);
            mates.RemoveAll(m => m.Def.Id == "corpo:raid");
            opY += rs.Height + Gap * 3;
        }
        if (mates.Any(m => m.Def.Id == "corpo:op"))
        {
            var os = SizeOf("corpo:op");
            _rects["corpo:op"] = new Rectangle(new Point(right ? _screen.Left + margin : _screen.Right - margin - os.Width, opY), os);
            mates.RemoveAll(m => m.Def.Id == "corpo:op");
        }
        for (var k = 0; k < mates.Count; k++)
        {
            var mc = Math.Min(4, mates.Count);
            var mx0 = right ? _screen.Left + margin : _screen.Right - margin - mc * TileW - (mc - 1) * Gap;
            _rects[mates[k].Def.Id] = new Rectangle(mx0 + k % 4 * (TileW + Gap), _screen.Top + 120 + k / 4 * (TileH + Gap), TileW, TileH);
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
        // Poignée de largeur (bord droit d'une carte)
        for (var i = _cards.Count - 1; i >= 0; i--)
        {
            var id = _cards[i].Def.Id;
            if (!Resizable(id) || !_rects.TryGetValue(id, out var hr)) continue;
            var h = GripRect(Local(hr)); h.Inflate((int)(4 * _scale), (int)(4 * _scale));
            if (!h.Contains(e.Location)) continue;
            _resize = id; _resizeStartX = e.X; _resizeStartW = WidthOf(id);
            // Une carte de la grille devient libre à sa place actuelle (la grille garde des cases égales)
            if (!_positions.ContainsKey(id))
                _positions[id] = new PointF((float)(hr.X - _screen.X) / _screen.Width, (float)(hr.Y - _screen.Y) / _screen.Height);
            Capture = true;
            return;
        }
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
        if (_resize != null)
        {
            // Largeur de 1× à 3×, par pas de 0,25
            var f = _resizeStartW + (e.X - _resizeStartX) / (float)CellW;
            f = MathF.Round(Math.Clamp(f, 1f, 3f) * 4) / 4;
            _positions[WidthKey + _resize] = new PointF(f, 0);
            if (_positions.TryGetValue(_resize, out var pos))
            {
                var sz = SizeOf(_resize);
                var px = Math.Min((int)(pos.X * _screen.Width), Math.Max(0, _screen.Width - sz.Width));
                _rects[_resize] = new Rectangle(new Point(_screen.X + px, _screen.Y + (int)(pos.Y * _screen.Height)), sz);
            }
            else LayoutCards(_corner);
            Cursor = Cursors.SizeWE;
            Invalidate();
            return;
        }
        Cursor = _cards.Any(c => Resizable(c.Def.Id) && _rects.TryGetValue(c.Def.Id, out var hr) && GripRect(Local(hr)).Contains(e.Location)) ? Cursors.SizeWE
            : _drag != null || _cards.Any(c => _rects.TryGetValue(c.Def.Id, out var r) && Local(r).Contains(e.Location)) ? Cursors.SizeAll
            : _btnSave.Contains(e.Location) || _btnCancel.Contains(e.Location) || _btnReset.Contains(e.Location) ? Cursors.Hand : Cursors.Default;
        if (_drag == null) return;
        // Aimantation tous les 8 px pour aligner facilement
        var x = (e.X - _dragOffset.X + Bounds.X - _screen.X) / 8 * 8;
        var y = (e.Y - _dragOffset.Y + Bounds.Y - _screen.Y) / 8 * 8;
        var dsz = SizeOf(_drag);
        x = Math.Clamp(x, 0, Math.Max(0, _screen.Width - dsz.Width));
        y = Math.Clamp(y, 0, Math.Max(0, _screen.Height - dsz.Height));
        _positions[_drag] = new PointF((float)x / _screen.Width, (float)y / _screen.Height);
        _rects[_drag] = new Rectangle(new Point(_screen.X + x, _screen.Y + y), dsz);
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (_resize != null) { _resize = null; Capture = false; return; }
        if (_drag == null) return;
        _drag = null;
        Capture = false;
    }

    /* ---------------------------------------------------------- dessin */
    protected override void OnPaint(PaintEventArgs e)
    {
        if (_ulw) return;   // dessiné par Present()
        PaintAll(e.Graphics, false);
    }

    private void PaintAll(Graphics g, bool layered)
    {
        g.Clear(layered ? Color.Transparent : Editing ? BackColor : Key);
        // Sur fond transparent, l'anticrénelage ClearType laisse des bords sombres : on garde l'anticrénelage simple
        g.TextRenderingHint = layered ? System.Drawing.Text.TextRenderingHint.AntiAlias : System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        foreach (var (def, val) in _cards)
        {
            if (!_rects.TryGetValue(def.Id, out var r)) continue;
            var lr = Local(r);
            if (Editing)
            {
                using var bg = new SolidBrush(Color.FromArgb(20, 24, 30));
                g.FillRectangle(bg, lr);
            }
            if (def.Id == "corpo:raid") DrawRaid(g, lr);
            else if (def.Id == "corpo:op") DrawOperation(g, lr);
            else if (_mates.TryGetValue(def.Id, out var mate)) DrawMate(g, lr, mate);
            else DrawCard(g, lr, def, val);
            if (Editing)
            {
                using var pen = new Pen(def.Id == _drag ? Color.FromArgb(229, 9, 20) : Color.FromArgb(150, 229, 9, 20), def.Id == _drag ? 2f : 1f)
                { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash };
                g.DrawRectangle(pen, lr.X, lr.Y, lr.Width - 1, lr.Height - 1);
                if (Resizable(def.Id))
                {
                    // Poignée rouge pour allonger la carte
                    var h = GripRect(lr);
                    using var hb = new SolidBrush(def.Id == _resize ? Color.FromArgb(255, 70, 70) : Color.FromArgb(229, 9, 20));
                    using var hp = Rounded(h, (int)(3 * _scale));
                    g.FillPath(hb, hp);
                    using var hw = new Pen(Color.FromArgb(200, 255, 255, 255), 1f);
                    g.DrawPath(hw, hp);
                }
            }
        }
        if (HelmetWarning is float o2 && !Editing) DrawHelmet(g, Local(_helmetRect), o2);
        // Bandeau de validation dessiné en dernier : toujours au-dessus des cartes
        if (Editing) DrawBanner(g);
        if (_alertText != null && !Editing)
        {
            var rect = Local(_alertRect);
            using (var bg = new SolidBrush(_alertMajor ? Color.FromArgb(229, 9, 20) : Color.FromArgb(200, 120, 20))) g.FillRectangle(bg, rect);
            using var white = new SolidBrush(Color.White);
            g.DrawString("⚠ " + _alertText, _alert, white, new RectangleF(rect.X + 14, rect.Y + 10, rect.Width - 28, rect.Height - 14));
        }
    }

    /// <summary>Bandeau « CASQUE ! » qui clignote (rouge vif / rouge sombre deux fois par seconde).</summary>
    private void DrawHelmet(Graphics g, Rectangle r, float o2)
    {
        var s = _scale;
        var on = DateTime.Now.Millisecond < 500;
        using (var bg = new SolidBrush(on ? Color.FromArgb(229, 9, 20) : Color.FromArgb(90, 6, 10)))
        using (var path = Rounded(r, (int)(10 * s)))
        {
            g.FillPath(bg, path);
            using var pen = new Pen(on ? Color.FromArgb(255, 140, 145) : Color.FromArgb(229, 9, 20), 2f * s);
            g.DrawPath(pen, path);
        }
        // Casque stylisé barré
        var ic = new RectangleF(r.X + 18 * s, r.Y + (r.Height - 42 * s) / 2, 42 * s, 42 * s);
        using (var pen = new Pen(Color.White, 3.2f * s) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
        {
            g.DrawArc(pen, ic.X + 3 * s, ic.Y + 3 * s, ic.Width - 6 * s, ic.Height - 4 * s, 180, 180);
            g.DrawLine(pen, ic.X + 3 * s, ic.Y + ic.Height / 2 + 1, ic.X + 3 * s, ic.Bottom - 8 * s);
            g.DrawLine(pen, ic.Right - 3 * s, ic.Y + ic.Height / 2 + 1, ic.Right - 3 * s, ic.Bottom - 8 * s);
            g.DrawLine(pen, ic.X + 3 * s, ic.Bottom - 8 * s, ic.Right - 3 * s, ic.Bottom - 8 * s);
            g.DrawArc(pen, ic.X + 10 * s, ic.Y + 12 * s, ic.Width - 20 * s, 14 * s, 0, 180);
        }
        using (var slash = new Pen(Color.FromArgb(255, 230, 120), 4f * s) { StartCap = System.Drawing.Drawing2D.LineCap.Round, EndCap = System.Drawing.Drawing2D.LineCap.Round })
            g.DrawLine(slash, ic.X - 2 * s, ic.Bottom - 2 * s, ic.Right + 2 * s, ic.Y + 2 * s);
        using var big = new Font("Segoe UI", 20f * s, FontStyle.Bold);
        using var small = new Font("Segoe UI", 9.5f * s, FontStyle.Bold);
        using var white = new SolidBrush(Color.White);
        using var soft = new SolidBrush(Color.FromArgb(235, 255, 255, 255));
        var tx = ic.Right + 16 * s;
        g.DrawString("CASQUE !", big, white, tx, r.Y + 8 * s);
        g.DrawString($"Air non respirable · oxygène en baisse : {Math.Round(o2 * 100)} %", small, soft, tx + 2 * s, r.Y + 44 * s);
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
            using var bg = new SolidBrush(Bg(Color.FromArgb(14, 17, 22)));
            using var border = new Pen(Bg(Color.FromArgb(48, 54, 62)));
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

    /* ---------------------------------------------- carte Corpo en direct */
    // Bonhomme des blessures (même tracé que la page du programme), repère 120 × 268
    private static readonly (string Zone, string D)[] Figure =
    {
        ("head", "M56.8 1 52.6 1.8 47.4 3.8 43.2 6.6 39.4 10.2 37.2 13.2 35.2 17 33.8 22 33.4 27.6 33.8 31.2 35.4 36.8 38 41.6 42.4 46.6 47.2 50 52.6 52.2 56.8 53 62 53 66 52.2 71 50.2 75.2 47.4 78.8 43.8 81.4 40 83.8 34.4 84.8 29.2 84.8 24.4 84 19.8 81.8 14.2 79.2 10.4 75.2 6.4 71.6 4 67 2 62.2 1Z"),
        ("torso", "M31.6 59.6 28.4 62 26.8 63.8 25.2 66.8 24.6 69.6 24.6 151 25.4 153.4 27.8 155.4 29.8 156 88.4 156 91.2 155 93 153 93.6 151.2 93.6 69.8 93.2 67.4 92.2 65 90.8 63 87 59.8 83 57.8 77.2 56.4 71.4 56.4 71.2 56.2 69.6 56.4 66.6 56.4 66.4 56.2 41.2 56.4 37.2 57.2 34.8 58Z"),
        ("leftArm", "M97 65.2 96.2 65.6 96 66 96.8 69.6 96.8 142.6 97.4 145 98.4 147 100.8 149.6 103 150.8 104.8 151.4 107 151.6 109.8 151 112.4 149.6 114 148 114.8 146.6 116 143.2 116.2 141.6 116.2 99.4 116 99.2 115.8 93.6 115.2 89.2 114 83.8 112.6 80 110.4 75.6 107.4 71.6 103.8 68.2 99.8 65.8Z"),
        ("rightArm", "M21.2 65 19 65.2 14.8 67.6 10.2 71.8 8.2 74.4 6.4 77.2 4.6 81.2 2.8 87.2 1.8 94.8 1.8 98 1.6 98.2 1.6 141.4 1.8 143 2.4 145.2 4 148 6.4 150.2 9.8 151.4 13.2 151.4 17 149.8 20 146.4 21 144 21.4 141.8 21.4 68.2 22 65.8Z"),
        ("leftLeg", "M63.8 159.2 62.6 160 62.2 161 62.2 260.6 62.4 261.4 64 264.2 66.4 265.6 67.8 266 71.2 266 71.4 266.2 72.2 266 90 266 90.2 266.2 95 266 97.6 265 99.2 263.4 100.2 261.6 100.4 258.4 100 256.8 98 253.2 95.2 250.4 92.2 248.2 91 246.8 91 160.8 90.6 160 89.4 159.2Z"),
        ("rightLeg", "M29 159.2 28.2 159.6 27.4 160.8 27.4 246.8 26.8 247.6 22.2 251.2 20 253.6 18 257.6 17.8 260.8 18.2 262.2 19 263.6 20.6 265 23 266 26 266 26.2 266.2 27.8 266 51 266 53.6 265 55.2 263.6 56.2 261.8 56.6 259.8 56.6 255 56.4 254.8 56.4 251.2 56.6 251 56.4 249.6 56.6 247.8 56.6 243.4 56.4 243.2 56.4 237.4 56.6 237.2 56.6 234.6 56.4 234.4 56.6 234.2 56.6 230.2 56.4 230 56.4 226 56.6 225.8 56.6 223.8 56.4 223.6 56.6 222.6 56.6 217.6 56.4 217.4 56.4 212.8 56.6 212.6 56.6 200.8 56.4 200.6 56.4 198.4 56.6 198.2 56.6 188 56.4 187.8 56.6 163 56.4 162.8 56.4 160.6 55.6 159.6 54.8 159.2Z")
    };
    private static readonly Dictionary<string, PointF[]> FigurePoints = Figure.ToDictionary(f => f.Zone, f =>
    {
        var n = f.D.Trim('M', 'Z').Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => float.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        return Enumerable.Range(0, n.Length / 2).Select(i => new PointF(n[2 * i], n[2 * i + 1])).ToArray();
    });
    // Dégradé haut, bas et contour : sain, puis T3 légère, T2 moyenne, T1 grave
    private static readonly Dictionary<int, (Color Top, Color Bottom, Color Line)> FigureFill = new()
    {
        [0] = (Color.FromArgb(0x6C, 0xF5, 0x1E), Color.FromArgb(0x1F, 0xA3, 0x00), Color.FromArgb(0x8B, 0xFF, 0x3C)),
        [3] = (Color.FromArgb(0xFF, 0xD3, 0xA1), Color.FromArgb(0xFB, 0x92, 0x3C), Color.FromArgb(0xFF, 0xE2, 0xBF)),
        [2] = (Color.FromArgb(0xFF, 0x9A, 0x3D), Color.FromArgb(0xC2, 0x41, 0x0C), Color.FromArgb(0xFF, 0xB3, 0x6B)),
        [1] = (Color.FromArgb(0xFF, 0x5A, 0x5F), Color.FromArgb(0xB0, 0x06, 0x0F), Color.FromArgb(0xFF, 0x8A, 0x8E))
    };
    private static readonly Color Unknown = Color.FromArgb(70, 74, 80);

    private void DrawFigure(Graphics g, RectangleF box, Dictionary<string, int>? zones)
    {
        var k = Math.Min(box.Width / 124f, box.Height / 272f);
        var ox = box.X + (box.Width - 120 * k) / 2;
        var oy = box.Y + (box.Height - 268 * k) / 2;
        foreach (var (zone, _) in Figure)
        {
            var pts = FigurePoints[zone].Select(p => new PointF(ox + p.X * k, oy + p.Y * k)).ToArray();
            var tier = zones != null && zones.TryGetValue(zone, out var t) && FigureFill.ContainsKey(t) ? t : 0;
            var (top, bottom, line) = FigureFill[tier];
            if (zones == null) { top = Unknown; bottom = Color.FromArgb(48, 52, 58); line = Color.FromArgb(96, 100, 108); }
            var bounds = new RectangleF(ox, oy, 120 * k, 268 * k);
            using var brush = new System.Drawing.Drawing2D.LinearGradientBrush(bounds, top, bottom, 80f);
            using var pen = new Pen(line, Math.Max(1f, 2.2f * k));
            g.FillPolygon(brush, pts);
            g.DrawPolygon(pen, pts);
        }
    }

    private static Color HpColor(float? hp) => hp is not float v ? Color.FromArgb(160, 166, 175)
        : v <= 0.001f ? Color.FromArgb(229, 9, 20) : v < 0.2f ? Color.FromArgb(249, 115, 22) : v < 0.5f ? Color.FromArgb(245, 165, 36) : Color.FromArgb(74, 222, 128);

    /// <summary>Carte d'un membre : pseudo, vaisseau ou à pied, zone, bonhomme des blessures, points de vie.</summary>
    private static readonly Color HoloBlue = Color.FromArgb(92, 200, 255);
    // Bonhomme holographique (même dessin que dans le programme et sur le site), repère 100 × 200
    private static readonly (string Zone, string Path)[] HoloBody =
    {
        ("head", "M50 6 C59 6 63 13 63 21 C63 30 57 36 50 36 C43 36 37 30 37 21 C37 13 41 6 50 6 Z"),
        ("torso", "M36 42 L64 42 C70 44 72 50 71 58 L68 98 L32 98 L29 58 C28 50 30 44 36 42 Z"),
        ("leftArm", "M72 46 C78 48 81 54 82 62 L86 100 C86 104 80 105 79 101 L72 64 Z"),
        ("rightArm", "M28 46 C22 48 19 54 18 62 L14 100 C14 104 20 105 21 101 L28 64 Z"),
        ("leftLeg", "M52 102 L67 102 L66 150 L63 190 C63 194 55 194 55 190 L53 150 Z"),
        ("rightLeg", "M48 102 L33 102 L34 150 L37 190 C37 194 45 194 45 190 L47 150 Z"),
    };
    private static System.Drawing.Drawing2D.GraphicsPath SvgPath(string d, float x0, float y0, float k)
    {
        var p = new System.Drawing.Drawing2D.GraphicsPath();
        var t = d.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        PointF cur = default, start = default;
        PointF P(int i) => new(x0 + float.Parse(t[i], System.Globalization.CultureInfo.InvariantCulture) * k, y0 + float.Parse(t[i + 1], System.Globalization.CultureInfo.InvariantCulture) * k);
        for (var i = 0; i < t.Length;)
        {
            var c = t[i][0]; var rest = t[i][1..];
            if (rest.Length > 0) t[i] = rest; else i++;
            switch (c)
            {
                case 'M': cur = start = P(i); i += 2; p.StartFigure(); break;
                case 'L': { var n = P(i); p.AddLine(cur, n); cur = n; i += 2; break; }
                case 'C': { var a = P(i); var b = P(i + 2); var n = P(i + 4); p.AddBezier(cur, a, b, n); cur = n; i += 6; break; }
                case 'Z': p.CloseFigure(); cur = start; break;
                default: i++; break;
            }
        }
        return p;
    }
    private static void DrawHoloBody(Graphics g, RectangleF box, Dictionary<string, int>? zones, float s)
    {
        var k = Math.Min(box.Width / 100f, box.Height / 200f);
        var x0 = box.X + (box.Width - 100 * k) / 2; var y0 = box.Y + (box.Height - 200 * k) / 2;
        foreach (var (zone, d) in HoloBody)
        {
            var tier = zones != null && zones.TryGetValue(zone, out var tz) ? tz : 0;
            var c = tier > 0 && TierColor.TryGetValue(tier, out var tc) ? tc : HoloBlue;
            using var path = SvgPath(d, x0, y0, k);
            using (var fill = new SolidBrush(Color.FromArgb(tier > 0 ? 140 : 36, c))) g.FillPath(fill, path);
            using (var pen = new Pen(c, Math.Max(1f, 1.3f * s))) g.DrawPath(pen, path);
        }
    }
    /// <summary>Silhouette simple d'un vaisseau quand son hologramme n'est pas disponible.</summary>
    private static void DrawShipGlyph(Graphics g, RectangleF b, float s)
    {
        float cx = b.X + b.Width / 2, cy = b.Y + b.Height / 2, w = Math.Min(b.Width * .7f, b.Height * 1.6f), h = w * .45f;
        var pts = new[] { new PointF(cx, cy - h / 2), new PointF(cx + w * .12f, cy - h * .05f), new PointF(cx + w / 2, cy + h * .22f), new PointF(cx + w * .1f, cy + h * .18f),
            new PointF(cx + w * .07f, cy + h / 2), new PointF(cx - w * .07f, cy + h / 2), new PointF(cx - w * .1f, cy + h * .18f), new PointF(cx - w / 2, cy + h * .22f), new PointF(cx - w * .12f, cy - h * .05f) };
        using var fill = new SolidBrush(Color.FromArgb(40, HoloBlue));
        using var pen = new Pen(HoloBlue, Math.Max(1f, 1.3f * s));
        g.FillPolygon(fill, pts); g.DrawPolygon(pen, pts);
    }

    private void DrawMate(Graphics g, Rectangle t, CorpoMate m)
    {
        var s = MateS;
        using var white = new SolidBrush(Color.FromArgb(242, 243, 245));
        using var muted = new SolidBrush(Color.FromArgb(195, 200, 207));
        using var dim = new SolidBrush(Color.FromArgb(127, 138, 150));
        using var nameFont = new Font("Segoe UI Semibold", 8.5f * s, FontStyle.Bold);
        using var smallFont = new Font("Segoe UI", 6.8f * s);
        using var tinyFont = new Font("Segoe UI", 6.2f * s);
        using var badgeFont = new Font("Segoe UI Semibold", 5.8f * s, FontStyle.Bold);
        using var barFont = new Font("Segoe UI", 6.2f * s);
        using var valFont = new Font("Segoe UI Semibold", 6.4f * s, FontStyle.Bold);
        var nowrap = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        var right = new StringFormat(nowrap) { Alignment = StringAlignment.Far };
        var hp = m.Health;
        var dead = hp is float v0 && v0 <= 0.001f;
        // Fond sombre, bord bleu discret ; orange sous 50 % de vie, rouge sous 20 %
        var crit = hp is float hc && hc < 0.2f;
        var hurt = hp is float hh && hh < 0.5f;
        var tint = crit ? Color.FromArgb(200, 40, 8, 10) : Color.FromArgb(190, 10, 13, 18);
        var edge = crit ? Color.FromArgb(180, 255, 59, 66) : hurt ? Color.FromArgb(150, 255, 138, 31) : Color.FromArgb(50, 92, 200, 255);
        using (var path = Rounded(t, (int)(8 * s)))
        {
            using (var tb = new SolidBrush(Bg(tint))) g.FillPath(tb, path);
            using (var tp = new Pen(edge, crit || hurt ? 1.4f * s : 1f)) g.DrawPath(tp, path);
        }
        var pad = 7 * s;
        var x = t.X + pad; var w = t.Width - 2 * pad;
        var y = t.Y + 5 * s;
        // Badge d'état
        var (label, bc) = m.State switch
        {
            'f' => ("Sous le feu", Color.FromArgb(255, 106, 111)),
            'q' => ("En saut", HoloBlue),
            'v' => ("En vol", Color.FromArgb(95, 211, 138)),
            's' => ("Assis", Color.FromArgb(195, 200, 207)),
            'e' => ("EVA", Color.FromArgb(195, 200, 207)),
            _ => ("À pied", Color.FromArgb(195, 200, 207))
        };
        if (dead) (label, bc) = ("Mort", Color.FromArgb(255, 106, 111));
        var bw = g.MeasureString(label, badgeFont).Width + 4 * s;
        var badge = new RectangleF(t.Right - pad - bw, y + 2 * s, bw, 10 * s);
        using (var bp = Rounded(Rectangle.Round(badge), (int)(5 * s)))
        using (var bb = new SolidBrush(Color.FromArgb(46, bc))) g.FillPath(bb, bp);
        using (var bt = new SolidBrush(bc))
            g.DrawString(label, badgeFont, bt, badge, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
        g.DrawString(m.Name, nameFont, white, new RectangleF(x, y, w - bw - 3 * s, 14 * s), nowrap); y += 14 * s;
        g.DrawString(m.What, smallFont, muted, new RectangleF(x, y, w, 11 * s), nowrap); y += 10.5f * s;
        if (!string.IsNullOrEmpty(m.Where)) g.DrawString(m.Where, tinyFont, dim, new RectangleF(x, y, w, 10 * s), nowrap);
        y += 11 * s;
        // Barres en bas : coque et boucliers en vaisseau, puis vie
        var rows = m.InShip ? 3 : 1;
        var rowH = 9.5f * s;
        var barsTop = t.Bottom - 5 * s - rows * rowH;
        var vis = new RectangleF(t.X + 3 * s, y, t.Width - 6 * s, Math.Max(4, barsTop - y - 2 * s));
        // Lueur bleue derrière l'hologramme
        using (var glowPath = new System.Drawing.Drawing2D.GraphicsPath())
        {
            glowPath.AddEllipse(vis.X + vis.Width * .1f, vis.Y, vis.Width * .8f, vis.Height);
            using var glow = new System.Drawing.Drawing2D.PathGradientBrush(glowPath) { CenterColor = Color.FromArgb(40, HoloBlue), SurroundColors = new[] { Color.FromArgb(0, HoloBlue) } };
            g.FillPath(glow, glowPath);
        }
        if (m.InShip)
        {
            if (m.State == 'f')
                using (var ring = new Pen(Color.FromArgb(170, 255, 59, 66), 1f * s) { DashStyle = System.Drawing.Drawing2D.DashStyle.Dash })
                {
                    var d = Math.Min(vis.Width * .78f, vis.Height * 1.05f);
                    g.DrawEllipse(ring, vis.X + (vis.Width - d) / 2, vis.Y + (vis.Height - d) / 2, d, d);
                }
            var img = m.Holo != null && HoloStore.Ready ? MateHolos.Get(m.Holo, Math.Max(16, (int)vis.Width)) : null;
            if (img != null)
            {
                var k = Math.Min(vis.Width / img.Width, vis.Height / img.Height);
                var iw = img.Width * k; var ih = img.Height * k;
                g.DrawImage(img, vis.X + (vis.Width - iw) / 2, vis.Y + (vis.Height - ih) / 2, iw, ih);
            }
            else DrawShipGlyph(g, vis, s);
        }
        else
        {
            var bodyBox = new RectangleF(vis.X, vis.Y + 1 * s, vis.Width, vis.Height - 2 * s);
            DrawHoloBody(g, bodyBox, m.Zones, s);
            // Blessures listées à droite du bonhomme
            if (m.Zones is { Count: > 0 })
            {
                var ly = vis.Bottom - m.Zones.Count * 8.5f * s;
                foreach (var (zone, tier) in m.Zones.OrderBy(z => z.Value))
                {
                    var zname = zone switch { "head" => "Tête", "torso" => "Torse", "leftArm" => "Bras g.", "rightArm" => "Bras d.", "leftLeg" => "Jambe g.", "rightLeg" => "Jambe d.", _ => zone };
                    using var tb2 = new SolidBrush(TierColor.TryGetValue(tier, out var tc2) ? tc2 : Color.White);
                    var txt = $"T{tier} {zname}";
                    g.DrawString(txt, tinyFont, tb2, new RectangleF(t.X, ly, t.Right - pad - t.X, 9 * s), right);
                    ly += 8.5f * s;
                }
            }
        }
        void Bar(string name, float? v, Color c, string text, float yy)
        {
            g.DrawString(name, barFont, dim, new RectangleF(x, yy - 1 * s, 34 * s, rowH), nowrap);
            var bx = x + 34 * s; var bwid = Math.Max(4 * s, w - 34 * s - 32 * s);
            using (var track = new SolidBrush(Color.FromArgb(29, 34, 41))) g.FillRectangle(track, bx, yy + 2.5f * s, bwid, 3 * s);
            if (v is float vv && vv > 0.005f) using (var fill = new SolidBrush(c)) g.FillRectangle(fill, bx, yy + 2.5f * s, bwid * Math.Clamp(vv, 0, 1), 3 * s);
            using var vb = new SolidBrush(Color.FromArgb(232, 234, 237));
            g.DrawString(text, valFont, vb, new RectangleF(x, yy - 1 * s, w, rowH), right);
        }
        static string P(float? v) => v is float f ? $"{Math.Round(f * 100)} %" : "—";
        var by = barsTop;
        if (m.InShip)
        {
            Bar("Coque", m.Hull, HpColor(m.Hull), P(m.Hull), by); by += rowH;
            Bar("Boucl.", m.Shield, HoloBlue, P(m.Shield), by); by += rowH;
        }
        Bar("Vie", hp, HpColor(hp), hp is float hv2 ? (dead ? "Mort" : $"{Math.Round(hv2 * 100)} PV") : "—", by);
    }

    /* ---------------------------------------------- mode Raid */
    private static readonly Dictionary<int, Color> TierColor = new()
    {
        [1] = Color.FromArgb(255, 59, 66), [2] = Color.FromArgb(255, 138, 31), [3] = Color.FromArgb(255, 200, 107)
    };

    /// <summary>Raid en cours : titre et chrono, ordre en cours, puis chaque vaisseau (état, coque/boucliers) et son équipage.</summary>
    private void DrawOperation(Graphics g, Rectangle r)
    {
        var op = OperationShown;
        if (op == null) return;
        var s = _scale;
        using (var bg = new SolidBrush(Color.FromArgb(230, 14, 15, 18)))
        using (var path = Rounded(r, (int)(8 * s)))
            g.FillPath(bg, path);
        using var title = new Font("Segoe UI Semibold", 9.5f * s, FontStyle.Bold);
        using var timerF = new Font("Segoe UI Semibold", 11.5f * s, FontStyle.Bold);
        using var small = new Font("Segoe UI", 7.5f * s);
        using var smallB = new Font("Segoe UI", 7.5f * s, FontStyle.Bold);
        using var white = new SolidBrush(Color.White);
        using var muted = new SolidBrush(Color.FromArgb(150, 155, 163));
        using var blue = new SolidBrush(Color.FromArgb(111, 177, 255));
        var nf = new StringFormat { Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        var far = new StringFormat { Alignment = StringAlignment.Far, FormatFlags = StringFormatFlags.NoWrap };
        var pad = (int)(8 * s);
        var x = r.X + pad;
        var w = r.Width - pad * 2;
        var y = r.Y + (int)(6 * s);
        // Chrono : temps écoulé depuis le lancement, moins les pauses
        string timer = "—";
        if (op.StartedAt is DateTime st)
        {
            var end = op.PausedAt ?? DateTime.UtcNow;
            var el = end - st - TimeSpan.FromMilliseconds(op.PausedMs);
            if (el < TimeSpan.Zero) el = TimeSpan.Zero;
            timer = $"{(int)el.TotalHours:00}:{el.Minutes:00}:{el.Seconds:00}" + (op.PausedAt != null ? " ⏸" : op.Ended ? " ✓" : "");
        }
        var tw = g.MeasureString(timer, timerF).Width;
        g.DrawString(op.Title + (op.Phase != null ? " · " + op.Phase : ""), title, white, new RectangleF(x, y + 2 * s, w - tw - 6 * s, 18 * s), nf);
        g.DrawString(timer, timerF, white, new RectangleF(x, y, w, 20 * s), far);
        y += (int)(24 * s);
        if (op.Order != null)
        {
            g.DrawString("⚑ " + op.Order, small, blue, new RectangleF(x, y, w, 16 * s), nf);
            y += (int)(20 * s);
        }
        var blink = DateTime.Now.Millisecond < 500;
        foreach (var grp in op.Groups)
        {
            var tone = grp.Tone switch { 'r' => Color.FromArgb(255, 80, 86), 'b' => Color.FromArgb(111, 177, 255), 'g' => Color.FromArgb(61, 214, 140), _ => Color.FromArgb(133, 138, 145) };
            using (var gb = new SolidBrush(Color.FromArgb(170, 174, 182)))
                g.DrawString(grp.Title.ToUpperInvariant(), smallB, gb, new RectangleF(x, y + 3 * s, w * 0.65f, 14 * s), nf);
            if (grp.Status.Length > 0 && (grp.Tone != 'r' || blink))
                using (var sb = new SolidBrush(tone)) g.DrawString(grp.Status.ToUpperInvariant(), smallB, sb, new RectangleF(x, y + 3 * s, w, 14 * s), far);
            y += (int)(20 * s);
            if (grp.Hull != null)
            {
                // Coque (couleur selon l'état) et boucliers (bleu) côte à côte
                var half = (w - 6 * s) / 2;
                DrawBar(g, new RectangleF(x, y, half, 6 * s), grp.Hull.Value, HpColor(grp.Hull));
                DrawBar(g, new RectangleF(x + half + 6 * s, y, half, 6 * s), grp.Shield ?? 0, Color.FromArgb(50, 139, 255));
                y += (int)(14 * s);
            }
            foreach (var m in grp.Members)
            {
                DrawFrame(g, new Rectangle(x, y, w, OpMemberH), m, blink);
                y += OpMemberH + (int)(3 * s);
            }
        }
    }

    private static void DrawBar(Graphics g, RectangleF r, float v, Color c)
    {
        using var back = new SolidBrush(Color.FromArgb(42, 45, 51));
        g.FillRectangle(back, r);
        using var fill = new SolidBrush(c);
        g.FillRectangle(fill, r.X, r.Y, r.Width * Math.Clamp(v, 0, 1), r.Height);
    }

    private void DrawRaid(Graphics g, Rectangle r)
    {
        var (cols, _, n) = RaidGrid();
        var mates = MatesShown;
        var blink = DateTime.Now.Millisecond < 500;
        for (var i = 0; i < n; i++)
        {
            var f = new Rectangle(r.X + (i % cols) * (FrameW + FrameGap), r.Y + (i / cols) * (FrameH + FrameGap), FrameW, FrameH);
            DrawFrame(g, f, mates[i], blink);
        }
    }

    /// <summary>Un cadre : pseudo en gras, vie en fond, badge de la blessure la plus grave, mini-bonhomme des zones touchées.</summary>
    private void DrawFrame(Graphics g, Rectangle f, CorpoMate m, bool blink)
    {
        var s = _scale;
        var hp = m.Health;
        var dead = hp is float d0 && d0 <= 0.001f;
        var col = HpColor(hp);
        using (var bg = new SolidBrush(dead ? Color.FromArgb(80, 8, 12) : Color.FromArgb(10, 12, 16)))
        using (var path = Rounded(f, (int)(4 * s)))
            g.FillPath(bg, path);
        if (hp is float hv && hv > 0.005f && !dead)
        {
            var w = (int)(f.Width * Math.Clamp(hv, 0, 1));
            using var fill = new SolidBrush(Color.FromArgb(82, col));
            g.FillRectangle(fill, f.X + 1, f.Y + 1, Math.Max(0, w - 2), f.Height - 2);
            using var line = new SolidBrush(col);
            g.FillRectangle(line, f.X + 1, f.Bottom - (int)(3 * s) - 1, Math.Max(0, w - 2), (int)(3 * s));
        }
        var edge = dead ? Color.FromArgb(229, 9, 20) : hp is float he && he < 0.2f ? Color.FromArgb(249, 115, 22) : hp is float hl && hl < 0.5f ? Color.FromArgb(200, 245, 165, 36) : Color.FromArgb(60, 255, 255, 255);
        using (var pen = new Pen(edge, hp is float hc && hc < 0.2f && !dead ? 2f : 1f))
        using (var path = Rounded(f, (int)(4 * s)))
            g.DrawPath(pen, path);

        // Côté droit : mini-bonhomme, puis vie (ou MORT), puis badge Tx
        var x = f.Right - (int)(6 * s);
        var bodyW = 16 * s * 0.85f;
        var bodyH = 26 * s * 0.85f;
        x -= (int)bodyW;
        DrawMiniBody(g, new RectangleF(x, f.Y + (f.Height - bodyH) / 2, bodyW, bodyH), m.Zones);
        x -= (int)(5 * s);
        using var smallBold = new Font("Segoe UI", 7.5f * s, FontStyle.Bold);
        var right = new StringFormat { Alignment = StringAlignment.Far, LineAlignment = StringAlignment.Center, FormatFlags = StringFormatFlags.NoWrap };
        var hpText = dead ? "MORT" : hp is float hv2 ? $"{Math.Round(hv2 * 100)}" : "";
        var hpW = (int)Math.Ceiling(g.MeasureString(hpText.Length > 0 ? hpText : "0", smallBold).Width);
        using (var hb = new SolidBrush(dead ? Color.FromArgb(255, 90, 95) : Color.FromArgb(215, 255, 255, 255)))
            g.DrawString(hpText, smallBold, hb, new RectangleF(x - hpW, f.Y, hpW, f.Height), right);
        x -= hpW + (int)(5 * s);
        var worst = m.Zones is { Count: > 0 } z ? z.Values.Where(TierColor.ContainsKey).DefaultIfEmpty(0).Min() : 0;
        if (worst > 0 && !dead)
        {
            using var tf = new Font("Segoe UI", 7f * s, FontStyle.Bold);
            var label = $"T{worst}";
            var tw = (int)(g.MeasureString(label, tf).Width + 4 * s);
            var th = (int)(14 * s);
            var tb = new Rectangle(x - tw, f.Y + (f.Height - th) / 2, tw, th);
            var tc = TierColor[worst];
            var on = worst != 1 || blink;
            using (var bb = new SolidBrush(on ? tc : Color.FromArgb(110, tc)))
            using (var path = Rounded(tb, (int)(3 * s)))
                g.FillPath(bb, path);
            using var tt = new SolidBrush(worst == 1 ? Color.White : Color.FromArgb(18, 10, 5));
            g.DrawString(label, tf, tt, tb, new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
            x = tb.X - (int)(5 * s);
        }
        // Pseudo en gras
        using var nameFont = new Font("Segoe UI", 9.5f * s, dead ? FontStyle.Bold | FontStyle.Strikeout : FontStyle.Bold);
        var left = new StringFormat { LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap };
        var nameRect = new RectangleF(f.X + 8 * s, f.Y, Math.Max(10, x - f.X - 8 * s), f.Height);
        using (var shadow = new SolidBrush(Color.FromArgb(200, 0, 0, 0)))
            g.DrawString(m.Name, nameFont, shadow, new RectangleF(nameRect.X + 1, nameRect.Y + 1, nameRect.Width, nameRect.Height), left);
        using (var nb = new SolidBrush(dead ? Color.FromArgb(150, 255, 255, 255) : Color.White))
            g.DrawString(m.Name, nameFont, nb, nameRect, left);
    }

    /// <summary>Mini-bonhomme : tête, torse, bras, jambes ; zones blessées dans la couleur du niveau.</summary>
    private static void DrawMiniBody(Graphics g, RectangleF b, Dictionary<string, int>? zones)
    {
        var k = Math.Min(b.Width / 14f, b.Height / 22f);
        var ox = b.X + (b.Width - 14 * k) / 2;
        var oy = b.Y + (b.Height - 22 * k) / 2;
        Color C(string zone) => zones == null ? Color.FromArgb(28, 255, 255, 255)
            : zones.TryGetValue(zone, out var t) && TierColor.TryGetValue(t, out var c) ? c : Color.FromArgb(80, 255, 255, 255);
        RectangleF R(float x, float y, float w, float h) => new(ox + x * k, oy + y * k, w * k, h * k);
        using (var br = new SolidBrush(C("head"))) g.FillEllipse(br, R(4.4f, .4f, 5.2f, 5.2f));
        using (var br = new SolidBrush(C("torso"))) g.FillRectangle(br, R(4.2f, 6.4f, 5.6f, 7.2f));
        using (var br = new SolidBrush(C("rightArm"))) g.FillRectangle(br, R(1.2f, 6.6f, 2.3f, 6.6f));
        using (var br = new SolidBrush(C("leftArm"))) g.FillRectangle(br, R(10.5f, 6.6f, 2.3f, 6.6f));
        using (var br = new SolidBrush(C("rightLeg"))) g.FillRectangle(br, R(4.3f, 14.3f, 2.4f, 7.2f));
        using (var br = new SolidBrush(C("leftLeg"))) g.FillRectangle(br, R(7.3f, 14.3f, 2.4f, 7.2f));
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
        FreeDib();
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

    public void Reset() { _fired.Clear(); _badSince.Clear(); _current = null; NoHelmet = null; _o2.Clear(); _fallSince = null; _lastR = -1; }

    /// <summary>
    /// Alerte casque : air non respirable et oxygène du sang en baisse. La télémétrie ne dit pas si le casque
    /// est porté ; avec un casque, l'oxygène reste stable. Null = pas d'alerte, sinon le niveau d'oxygène (0 à 1).
    /// </summary>
    public float? NoHelmet { get; private set; }
    private readonly Queue<(DateTime At, float R)> _o2 = new();
    /// <summary>Blessure T3 au torse : l'oxygène du sang varie aussi avec la blessure, casque porté. Règle plus stricte (baisse continue).</summary>
    public bool TorsoT3 { get; set; }
    private DateTime? _fallSince;   // début de la baisse continue de l'oxygène
    private float _fallFrom, _lastR = -1;

    private void EvaluateHelmet(TelemetryFrame f, DateTime now)
    {
        if (f.GameState != 3 || f.Breathable || f.OxygenCur is not float o || f.OxygenMax is not float om || om <= 0)
        {
            NoHelmet = null; _o2.Clear(); _fallSince = null; _lastR = -1; return;
        }
        var r = Math.Clamp(o / om, 0, 1);
        // Baisse continue : chaque relevé plus bas (ou égal) que le précédent, depuis _fallSince
        if (_lastR < 0 || r > _lastR + 0.0005f) { _fallSince = null; }
        else if (r < _lastR - 0.0001f && _fallSince == null) { _fallSince = now; _fallFrom = _lastR; }
        _lastR = r;
        if (TorsoT3)
        {
            // Blessure T3 au torse : alarme seulement si l'oxygène baisse sans interruption pendant 3 secondes
            _o2.Clear();
            var continuous = _fallSince is DateTime fs && now - fs >= TimeSpan.FromSeconds(3) && _fallFrom - r >= 0.004f;
            if (continuous && r < 0.985f) NoHelmet = r;
            else if (NoHelmet != null && (_fallSince == null || r >= 0.995f)) NoHelmet = null;
            else if (NoHelmet != null) NoHelmet = r;
            return;
        }
        _o2.Enqueue((now, r));
        while (_o2.Count > 0 && now - _o2.Peek().At > TimeSpan.FromSeconds(4)) _o2.Dequeue();
        var oldest = _o2.Peek().R;
        var falling = oldest - r >= 0.004f;          // baisse sur les 4 dernières secondes
        var rising = r - oldest >= 0.004f;           // casque remis : l'oxygène remonte
        if (NoHelmet == null)
        {
            if (falling && r < 0.985f) NoHelmet = r;
        }
        else if (rising || r >= 0.995f) NoHelmet = null;
        else NoHelmet = r;
    }

    /// <summary>Évalue l'image ; renvoie vrai si une nouvelle alerte vient de se déclencher.</summary>
    public bool Evaluate(TelemetryFrame f)
    {
        var now = DateTime.UtcNow;
        EvaluateHelmet(f, now);
        if (f.GameState != 3) return false;   // seulement en jeu
        var fresh = false;   // l'alerte casque a son propre son, joué en boucle par le programme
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
