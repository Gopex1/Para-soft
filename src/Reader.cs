using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace ParallaxSignature;

/// <param name="Raw">Nombre réellement lu quand il a été corrigé en un nombre qui correspond à un minerai.</param>
/// <param name="Alternatives">Autres nombres possibles quand des chiffres sont illisibles (5 ou 6, par exemple).</param>
/// <param name="Detail">Toutes les lectures (pour le diagnostic).</param>
public sealed record ReadResult(int? Value, int Votes, int Tries, Bitmap? Preview, int? Raw = null, int[]? Alternatives = null, string? Detail = null);

/// <summary>
/// Lecture du nombre : capture de la seule zone ciblée (en mémoire), agrandissement,
/// plusieurs réglages de contraste, lecteur de texte intégré à Windows, puis vote.
/// </summary>
public static partial class Reader
{
    private static OcrEngine? _engine;

    private static OcrEngine? Engine
    {
        get
        {
            if (_engine != null) return _engine;
            var en = new Windows.Globalization.Language("en-US");
            _engine = OcrEngine.IsLanguageSupported(en) ? OcrEngine.TryCreateFromLanguage(en) : null;
            _engine ??= OcrEngine.TryCreateFromUserProfileLanguages();
            return _engine;
        }
    }

    public static bool Available => Engine != null;

    /// <summary>
    /// Lecture de tout l'écran (écran de raffinage) : trois préparations de l'image,
    /// le texte de chacune est renvoyé pour être analysé et comparé.
    /// </summary>
    public static async Task<List<string>> ReadScreenTextsAsync(Rectangle screen)
    {
        var engine = Engine ?? throw new InvalidOperationException(
            "Le lecteur de texte de Windows n’est pas disponible. Ajoutez la langue « English (United States) » dans Paramètres Windows > Heure et langue.");
        using var shot = Capture(screen);
        var max = (int)OcrEngine.MaxImageDimension;
        var scale = Math.Min(1.0, (max - 16) / (double)Math.Max(shot.Width, shot.Height));
        using var src = scale < 1 ? Upscale(shot, scale) : (Bitmap)shot.Clone();
        var texts = new List<string>();

        texts.Add(await RecognizeLinesAsync(engine, src));                       // image telle quelle
        var lum = Measure(src, Feature.Luminance);
        using (var inv = Gray(lum, src.Width, src.Height, invert: true))         // texte sombre sur fond clair
            texts.Add(await RecognizeLinesAsync(engine, inv));
        using (var bin = Binarize(lum, src.Width, src.Height, 110))              // contraste fort
            texts.Add(await RecognizeLinesAsync(engine, bin));
        return texts;
    }

    /// <summary>
    /// Lit le texte d'un panneau (ex. RESULTS du scanner de minage). quick = 2 lectures (lecture auto),
    /// sinon 4 (touche). Renvoie aussi une empreinte de l'image pour ne pas relire un panneau inchangé.
    /// </summary>
    public static async Task<(List<string>? Texts, long Hash)> ReadPanelAsync(Rectangle zone, bool quick, long skipIfHash = 0, bool saveDiagnostic = true)
    {
        var engine = Engine ?? throw new InvalidOperationException(
            "Le lecteur de texte de Windows n’est pas disponible. Ajoutez la langue « English (United States) » dans Paramètres Windows > Heure et langue.");
        using var shot = Capture(zone);
        var hash = Fingerprint(shot);
        if (skipIfHash != 0 && hash == skipIfHash) return (null, hash);   // image inchangée : pas de lecture
        if (!quick && saveDiagnostic) Diagnostic.Save(shot);
        var max = (int)OcrEngine.MaxImageDimension;
        var factor = Math.Min(3.0, (max - 16) / (double)Math.Max(shot.Width, shot.Height));
        using var big = Upscale(shot, factor);
        var lum = Measure(big, Feature.Luminance);
        var texts = new List<string>();
        using (var inv = Gray(lum, big.Width, big.Height, invert: true))
            texts.Add(await RecognizeLinesAsync(engine, inv, rows: true));
        texts.Add(await RecognizeLinesAsync(engine, big, rows: true));
        if (!quick)
        {
            using (var bin = Binarize(lum, big.Width, big.Height, 120)) texts.Add(await RecognizeLinesAsync(engine, bin, rows: true));
            var white = Measure(big, Feature.White);
            using (var w = Gray(white, big.Width, big.Height, invert: true)) texts.Add(await RecognizeLinesAsync(engine, w, rows: true));
            // Texte seul (fond clair ou soleil derrière le panneau) : on ne garde que les pixels très lumineux
            using (var hi = Binarize(lum, big.Width, big.Height, 200)) texts.Add(await RecognizeLinesAsync(engine, hi, rows: true));
        }
        return (texts, hash);
    }

    /// <summary>Empreinte grossière (image réduite à 16 × 16 niveaux de gris).</summary>
    private static long Fingerprint(Bitmap bmp)
    {
        using var small = new Bitmap(16, 16, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(small))
        {
            g.InterpolationMode = InterpolationMode.Bilinear;
            g.DrawImage(bmp, 0, 0, 16, 16);
        }
        long h = 17;
        for (var y = 0; y < 16; y++)
        for (var x = 0; x < 16; x++)
        {
            var c = small.GetPixel(x, y);
            h = h * 31 + ((c.R + c.G + c.B) / 3 >> 4);   // 16 niveaux : ignore le léger scintillement
        }
        return h;
    }

    private static Bitmap Gray(byte[] values, int w, int h, bool invert)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var buf = new byte[data.Stride * h];
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var v = values[y * w + x];
                if (invert) v = (byte)(255 - v);
                var i = y * data.Stride + x * 4;
                buf[i] = v; buf[i + 1] = v; buf[i + 2] = v; buf[i + 3] = 255;
            }
            Marshal.Copy(buf, 0, data.Scan0, buf.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return bmp;
    }

    private static async Task<string> RecognizeLinesAsync(OcrEngine engine, Bitmap bmp, bool rows = false)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        using var ras = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(ras.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(ms.ToArray());
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }
        ras.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(ras);
        using var soft = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        // Un seul passage du lecteur de Windows à la fois (lecture de signature, valeur des cailloux…)
        await OcrGate.WaitAsync();
        OcrResult result;
        try { result = await engine.RecognizeAsync(soft); }
        finally { OcrGate.Release(); }
        return rows ? Rows(result) : string.Join("\n", result.Lines.Select(l => l.Text));
    }

    /// <summary>
    /// Texte rangé par lignes de l'image : le lecteur de Windows lit parfois un panneau colonne par colonne
    /// (pourcentages d'un côté, noms de l'autre). On regroupe les mots qui sont à la même hauteur, de gauche à droite.
    /// </summary>
    private static string Rows(OcrResult result)
    {
        var words = result.Lines.SelectMany(l => l.Words)
            .Select(w => (w.Text, X: w.BoundingRect.X, Cy: w.BoundingRect.Y + w.BoundingRect.Height / 2, H: w.BoundingRect.Height))
            .Where(w => w.H > 0).OrderBy(w => w.Cy).ToList();
        if (words.Count == 0) return "";
        var heights = words.Select(w => w.H).OrderBy(h => h).ToList();
        var tol = heights[heights.Count / 2] * 0.6;
        var rows = new List<List<(string Text, double X, double Cy, double H)>>();
        double rowCy = double.NaN;
        foreach (var w in words)
        {
            if (rows.Count > 0 && Math.Abs(w.Cy - rowCy) <= tol)
            {
                rows[^1].Add(w);
                rowCy = rows[^1].Average(x => x.Cy);
            }
            else
            {
                rows.Add(new() { w });
                rowCy = w.Cy;
            }
        }
        return string.Join("\n", rows.Select(r => string.Join(" ", r.OrderBy(x => x.X).Select(x => x.Text))));
    }

    /// <summary>Copie d'une partie de l'écran (en mémoire uniquement).</summary>
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint affinity);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);
    private struct RECT { public int Left, Top, Right, Bottom; }

    /// <summary>
    /// Capture d'une partie de l'écran. Si la fenêtre du programme est ouverte par-dessus cette partie,
    /// elle est rendue « transparente » pour la capture le temps de la prise : on lit le jeu derrière,
    /// pas le programme. La fenêtre reste visible pour le joueur.
    /// </summary>
    private static readonly SemaphoreSlim OcrGate = new(1, 1);
    private static readonly List<IntPtr> Shielded = new();

    /// <summary>Fenêtre du programme à rendre « transparente » pendant nos captures (bandeau, valeur…).</summary>
    public static void Shield(IntPtr handle, Func<Rectangle, bool>? covers = null)
    {
        lock (Shielded)
        {
            if (!Shielded.Contains(handle)) Shielded.Add(handle);
            if (covers != null) ShieldAreas[handle] = covers;
        }
    }
    /// <summary>
    /// Fenêtre étendue (cartes de télémétrie placées aux quatre coins) : on ne la retire de l'écran pendant la capture
    /// que si une carte recouvre vraiment la zone lue, sinon elle clignoterait à chaque lecture.
    /// </summary>
    private static readonly Dictionary<IntPtr, Func<Rectangle, bool>> ShieldAreas = new();

    public static Bitmap Capture(Rectangle r)
    {
        var hidden = new List<IntPtr>();     // fenêtre principale : rendue transparente pour la capture
        var removed = new List<IntPtr>();    // bandeaux : retirés un instant de l'écran
        IntPtr[] overlays;
        lock (Shielded) overlays = Shielded.ToArray();
        bool Covers(IntPtr h) => h != IntPtr.Zero && IsWindowVisible(h) && !IsIconic(h)
            && GetWindowRect(h, out var wr) && Rectangle.FromLTRB(wr.Left, wr.Top, wr.Right, wr.Bottom).IntersectsWith(r);
        var main = GameScreen.MainWindowHandle;
        if (Covers(main) && SetWindowDisplayAffinity(main, 0x11)) hidden.Add(main);
        foreach (var h in overlays)
        {
            if (h == main || !Covers(h)) continue;
            Func<Rectangle, bool>? area;
            lock (Shielded) ShieldAreas.TryGetValue(h, out area);
            if (area != null && !area(r)) continue;
            ShowWindow(h, 0); removed.Add(h);   // SW_HIDE
        }
        var hide = hidden.Count > 0 || removed.Count > 0;
        try
        {
            if (hide) Thread.Sleep(60);   // le temps que Windows applique le réglage à l'image affichée
            var bmp = new Bitmap(Math.Max(1, r.Width), Math.Max(1, r.Height), PixelFormat.Format32bppArgb);
            using var g = Graphics.FromImage(bmp);
            g.CopyFromScreen(r.X, r.Y, 0, 0, r.Size, CopyPixelOperation.SourceCopy);
            return bmp;
        }
        finally
        {
            foreach (var h in hidden) SetWindowDisplayAffinity(h, 0);
            foreach (var h in removed) ShowWindow(h, 4);   // SW_SHOWNOACTIVATE
        }
    }

    public static async Task<ReadResult> ReadScreenAsync(Rectangle zone, bool diagnostic, Func<int, bool>? plausible = null)
    {
        // Première image ; une seconde, 90 ms plus tard, seulement si la lecture n'est pas déjà sûre
        using var first = Capture(zone);
        if (diagnostic) Diagnostic.Save(first);
        var result = await ReadImagesAsync(new[] { first }, plausible);
        if (result.Value != null && result.Votes >= 4) return result;
        result.Preview?.Dispose();
        await Task.Delay(90);
        using var second = Capture(zone);
        return await ReadImagesAsync(new[] { first, second }, plausible);
    }

    /* Le nombre peut être blanc (casque) ou coloré (le casque ajoute des franges cyan,
       vertes et magenta autour des chiffres, sur un fond orangé). On essaie donc trois
       façons de mesurer la « clarté » d'un pixel, chacune avec plusieurs seuils. */
    private enum Feature { White, Luminance, BlueGreen }

    public static async Task<ReadResult> ReadImagesAsync(IEnumerable<Bitmap> sources, Func<int, bool>? plausible = null, bool badge = false)
    {
        var engine = Engine ?? throw new InvalidOperationException(
            "Le lecteur de texte de Windows n’est pas disponible. Ajoutez la langue « English (United States) » dans Paramètres Windows > Heure et langue.");
        var reads = new List<int?>();
        var images = new List<(Bitmap Image, int? Value)>();
        foreach (var src in sources)
        {
            var scale = Math.Min(Math.Max(4.0, 260.0 / src.Height), 2400.0 / src.Width);
            using var up = Upscale(src, Math.Max(1.0, scale));
            foreach (var feature in new[] { Feature.Luminance, Feature.BlueGreen, Feature.White })
            {
                var values = Measure(up, feature);
                foreach (var t in Thresholds(values, feature))
                {
                    var bin = Binarize(values, up.Width, up.Height, t);
                    var value = Parse(await RecognizeAsync(engine, bin), badge);
                    reads.Add(value);
                    images.Add((bin, value));
                }
            }
        }

        var counts = reads.Where(r => r.HasValue).GroupBy(r => r!.Value).ToDictionary(g => g.Key, g => g.Count());
        // L'icône de repère, à gauche du nombre, est parfois lue comme un chiffre de plus
        // (« 218,000 » au lieu de « 18,000 ») : quand les deux lectures existent, la courte l'emporte.
        foreach (var longer in counts.Keys.ToList())
        {
            var shorter = counts.Keys.FirstOrDefault(s => longer.ToString().Length == s.ToString().Length + 1 && longer.ToString().EndsWith(s.ToString()));
            // Seulement si la version longue ne correspond à aucun minerai (sinon « 18,000 » deviendrait « 8,000 »)
            if (plausible != null && (plausible(longer) || (shorter != 0 && !plausible(shorter)))) continue;
            if (shorter != 0 && counts.ContainsKey(shorter) && counts.ContainsKey(longer))
            {
                counts[shorter] += counts[longer];
                counts.Remove(longer);
            }
        }
        // Un 8 lu comme un 6 donne un nombre qui ne correspond à aucun minerai : à égalité ou presque,
        // la lecture qui correspond à un minerai connu l'emporte (si elle a au moins 2 lectures).
        var best = counts.OrderByDescending(kv => kv.Value).FirstOrDefault();
        if (plausible != null && best.Value > 0 && !plausible(best.Key))
        {
            var alt = counts.Where(kv => kv.Value >= 2 && kv.Value * 2 >= best.Value && plausible(kv.Key))
                            .OrderByDescending(kv => kv.Value).FirstOrDefault();
            if (alt.Value > 0) best = alt;
        }
        int? result = best.Value > 0 ? best.Key : null;
        int votes = best.Value;
        int? raw = null;
        int[]? alternatives = null;

        // Petits chiffres (écran de cockpit) : un 5 se lit 6, un 8 se lit 6… Quand le nombre lu ne
        // correspond à aucun minerai, on cherche les nombres de minerais qui ressemblent le plus à
        // l'ensemble des lectures. S'il en reste plusieurs à égalité, on les montre tous.
        if (plausible != null && (result == null || !plausible(result.Value)))
        {
            var fix = Correct(reads, plausible);
            if (fix.Best is int b)
            {
                raw = result;
                result = b;
                votes = fix.Support;
                alternatives = fix.Alternatives.Length > 0 ? fix.Alternatives : null;
            }
        }
        var detail = string.Join(", ", reads.Where(r => r.HasValue).GroupBy(r => r!.Value)
            .OrderByDescending(g => g.Count()).Select(g => $"{g.Key}×{g.Count()}"));

        Bitmap? preview = null;
        foreach (var (img, val) in images)
        {
            if (preview == null && val.HasValue && (result.HasValue && val.Value.ToString().EndsWith(result.Value.ToString()) || raw.HasValue && val.Value == raw.Value)) preview = img;
            else img.Dispose();
        }
        return new ReadResult(result, votes, reads.Count, preview, raw, alternatives, detail);
    }

    /// <summary>Paires de chiffres que le lecteur confond souvent sur les petits affichages.</summary>
    private static readonly HashSet<(char, char)> Confusable = new()
    {
        ('5', '6'), ('6', '8'), ('3', '8'), ('0', '8'), ('8', '9'), ('5', '3'), ('6', '0'), ('9', '0'), ('1', '7'), ('5', '8'), ('3', '9')
    };

    /// <summary>La lecture correspond-elle au nombre privé d'un seul chiffre « 1 » ?</summary>
    private static bool DropsOne(string full, string read)
    {
        if (full.Length != read.Length + 1) return false;
        for (var i = 0; i < full.Length; i++)
            if (full[i] == '1' && full.Remove(i, 1) == read) return true;
        return false;
    }

    private static double DigitSim(char a, char b) =>
        a == b ? 1 : Confusable.Contains((a, b)) || Confusable.Contains((b, a)) ? 0.5 : 0;

    /// <summary>Nombre de minerai le plus proche de toutes les lectures (et ceux à égalité).</summary>
    private static (int? Best, int[] Alternatives, int Support) Correct(List<int?> reads, Func<int, bool> plausible)
    {
        var strs = reads.Where(r => r.HasValue).Select(r => r!.Value.ToString()).ToList();
        if (strs.Count == 0) return (null, Array.Empty<int>(), 0);

        // Un « 1 » très fin disparaît parfois : « 770 » pour « 7,170 ». Si toutes les lectures sont trop
        // courtes d'un chiffre, on cherche le minerai qui redonne la lecture en retirant un seul « 1 ».
        var dict1 = SignatureData.Current.Select(o => o.Signature).Append(Decoder.DebrisSignature).Where(sg => sg > 0).Distinct()
            .SelectMany(sg => Enumerable.Range(1, 80).Select(k => sg * k)).Where(plausible).Distinct().ToList();
        var missingOne = dict1
            .Select(v => (v, hits: strs.Count(sr => DropsOne(v.ToString(), sr))))
            .Where(x => x.hits > 0).OrderByDescending(x => x.hits).ToList();
        var sameLen = strs.Any(sr => dict1.Any(v => v.ToString().Length == sr.Length));
        if (!sameLen && missingOne.Count > 0)
        {
            var topM = missingOne[0];
            var altsM = missingOne.Skip(1).Where(x => x.hits == topM.hits).Take(3).Select(x => x.v).ToArray();
            return (topM.v, altsM, 0);
        }
        var len = strs.GroupBy(s => s.Length).OrderByDescending(g => g.Count()).ThenByDescending(g => g.Key).First().Key;
        var same = strs.Where(s => s.Length == len).ToList();

        var dict = SignatureData.Current.Select(o => o.Signature).Append(Decoder.DebrisSignature).Where(s => s > 0).Distinct()
            .SelectMany(s => Enumerable.Range(1, 80).Select(r => s * r))
            .Where(v => v.ToString().Length == len && plausible(v)).Distinct();
        var scored = dict.Select(v =>
        {
            var c = v.ToString();
            double sc = 0;
            foreach (var s in same)
                for (var i = 0; i < len; i++) sc += DigitSim(s[i], c[i]);
            return (Value: v, Score: sc);
        }).OrderByDescending(x => x.Score).ToList();
        if (scored.Count == 0) return (null, Array.Empty<int>(), 0);

        var top = scored[0];
        // En moyenne, au plus un chiffre faux (ou deux chiffres confondus) par lecture
        if (top.Score / same.Count < len - 1) return (null, Array.Empty<int>(), 0);
        var alts = scored.Skip(1).Where(x => x.Score >= top.Score * 0.97).Take(3).Select(x => x.Value).ToArray();
        var support = same.Count(s => s == top.Value.ToString());
        return (top.Value, alts, support);
    }

    private static Bitmap Upscale(Bitmap src, double scale)
    {
        var w = Math.Max(1, (int)(src.Width * scale));
        var h = Math.Max(1, (int)(src.Height * scale));
        var dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(dst);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
        g.DrawImage(src, new Rectangle(0, 0, w, h));
        return dst;
    }

    /// <summary>Clarté de chaque pixel selon la mesure choisie.</summary>
    private static byte[] Measure(Bitmap bmp, Feature feature)
    {
        var data = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        try
        {
            var stride = data.Stride;
            var buf = new byte[stride * bmp.Height];
            Marshal.Copy(data.Scan0, buf, 0, buf.Length);
            var mins = new byte[bmp.Width * bmp.Height];
            for (var y = 0; y < bmp.Height; y++)
            for (var x = 0; x < bmp.Width; x++)
            {
                var i = y * stride + x * 4;
                int b = buf[i], g = buf[i + 1], r = buf[i + 2];
                mins[y * bmp.Width + x] = (byte)(feature switch
                {
                    Feature.White => Math.Min(r, Math.Min(g, b)),             // blanc pur
                    Feature.BlueGreen => Math.Max(g, b),                       // ignore l'orangé du fond et de l'icône
                    _ => (r * 299 + g * 587 + b * 114) / 1000                  // luminosité
                });
            }
            return mins;
        }
        finally
        {
            bmp.UnlockBits(data);
        }
    }

    /// <summary>Texte blanc → noir sur fond blanc.</summary>
    private static Bitmap Binarize(byte[] mins, int w, int h, int threshold)
    {
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var stride = data.Stride;
            var buf = new byte[stride * h];
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var v = mins[y * w + x] > threshold ? (byte)0 : (byte)255;
                var i = y * stride + x * 4;
                buf[i] = v; buf[i + 1] = v; buf[i + 2] = v; buf[i + 3] = 255;
            }
            Marshal.Copy(buf, 0, data.Scan0, buf.Length);
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return bmp;
    }

    /// <summary>Seuils fixes + deux seuils adaptés à la luminosité de la zone.</summary>
    private static IEnumerable<int> Thresholds(byte[] mins, Feature feature)
    {
        var hist = new int[256];
        foreach (var v in mins) hist[v]++;
        int acc = 0, top = 255;
        for (var v = 255; v >= 0; v--)
        {
            acc += hist[v];
            if (acc >= mins.Length * 0.003) { top = v; break; }
        }
        var fixedOnes = feature == Feature.White ? new[] { 175, 200, 220 } : new[] { 140, 165 };
        return fixedOnes.Concat(new[] { Math.Clamp(top - 30, 110, 245), Math.Clamp(top - 60, 100, 240) }).Distinct();
    }

    private static async Task<string> RecognizeAsync(OcrEngine engine, Bitmap bmp)
    {
        // Marge blanche autour du nombre : le lecteur de Windows lit nettement mieux un texte qui ne touche pas les bords
        var margin = Math.Max(16, bmp.Height / 3);
        using var padded = new Bitmap(bmp.Width + margin * 2, bmp.Height + margin * 2, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(padded))
        {
            g.Clear(Color.White);
            g.DrawImageUnscaled(bmp, margin, margin);
        }
        using var ms = new MemoryStream();
        padded.Save(ms, ImageFormat.Png);
        using var ras = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(ras.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(ms.ToArray());
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }
        ras.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(ras);
        using var soft = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        // Un seul passage du lecteur de Windows à la fois (lecture de signature, valeur des cailloux…)
        await OcrGate.WaitAsync();
        OcrResult result;
        try { result = await engine.RecognizeAsync(soft); }
        finally { OcrGate.Release(); }
        return result.Text ?? "";
    }

    /// <summary>
    /// Le cadre orange de la signature (casque, véhicule) bouge avec la tête et le vaisseau :
    /// on le cherche par sa couleur autour de la zone, puis on lit seulement ce cadre.
    /// Renvoie le résultat, ou null si aucun cadre orange n'est trouvé.
    /// </summary>
    public static async Task<(ReadResult? Result, Rectangle? Badge)> ReadBadgeAroundAsync(Rectangle zone, Rectangle screen, Func<int, bool>? plausible)
    {
        var search = Rectangle.Intersect(screen, Rectangle.Inflate(zone, Math.Max(320, zone.Width * 3), Math.Max(240, zone.Height * 6)));
        using var region = Capture(search);
        var box = FindBadge(region);
        if (box is not Rectangle b) return (null, null);
        var pad = Math.Max(3, b.Height / 3);
        var crop = Rectangle.Intersect(new Rectangle(0, 0, region.Width, region.Height), Rectangle.Inflate(b, pad, pad));
        using var img = region.Clone(crop, region.PixelFormat);
        Diagnostic.Save(img);
        var result = await ReadImagesAsync(new[] { img }, plausible, badge: true);
        return (result, new Rectangle(search.X + crop.X, search.Y + crop.Y, crop.Width, crop.Height));
    }

    /// <summary>Plus grand rectangle plein orangé (fond du cadre de signature), proche du centre.</summary>
    private static Rectangle? FindBadge(Bitmap bmp)
    {
        int w = bmp.Width, h = bmp.Height;
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        var mask = new bool[w * h];
        var white = new bool[w * h];
        try
        {
            var stride = data.Stride;
            var buf = new byte[stride * h];
            Marshal.Copy(data.Scan0, buf, 0, buf.Length);
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = y * stride + x * 4;
                int bl = buf[i], g = buf[i + 1], r = buf[i + 2];
                // fond orangé du cadre (pas le jaune des étiquettes « INCONNU » ni de l'icône de repère)
                mask[y * w + x] = r > 185 && r - bl > 70 && g > 85 && g < 200 && (g - bl) * 100 < (r - bl) * 65;
                white[y * w + x] = r > 190 && g > 190 && bl > 190;
            }
        }
        finally { bmp.UnlockBits(data); }

        var seen = new bool[w * h];
        var queue = new Queue<int>();
        Rectangle? best = null;
        double bestScore = 0;
        for (var start = 0; start < mask.Length; start++)
        {
            if (!mask[start] || seen[start]) continue;
            int minX = w, minY = h, maxX = 0, maxY = 0, area = 0;
            seen[start] = true;
            queue.Enqueue(start);
            while (queue.Count > 0)
            {
                var p = queue.Dequeue();
                int px = p % w, py = p / w;
                area++;
                if (px < minX) minX = px; if (px > maxX) maxX = px;
                if (py < minY) minY = py; if (py > maxY) maxY = py;
                void Visit(int q) { if (!seen[q] && mask[q]) { seen[q] = true; queue.Enqueue(q); } }
                if (px > 0) Visit(p - 1);
                if (px < w - 1) Visit(p + 1);
                if (py > 0) Visit(p - w);
                if (py < h - 1) Visit(p + w);
            }
            int bw = maxX - minX + 1, bh = maxY - minY + 1;
            if (bh < 8 || bh > 90 || bw < bh * 2 || bw > bh * 9 || area < 120) continue;
            var fill = area / (double)(bw * bh);
            if (fill < 0.35) continue;   // un cadre plein, pas un texte orange fin
            // Le cadre de signature contient un nombre écrit en blanc
            var whites = 0;
            for (var yy = minY; yy <= maxY; yy++)
            for (var xx = minX; xx <= maxX; xx++)
                if (white[yy * w + xx]) whites++;
            if (whites < 8) continue;
            // Le plus grand, et à taille égale le plus proche du centre de la zone cherchée
            var dist = Math.Abs(minX + bw / 2 - w / 2) + Math.Abs(minY + bh / 2 - h / 2);
            var score = area * fill / (1 + dist / (double)Math.Max(w, h));
            if (score > bestScore) { bestScore = score; best = new Rectangle(minX, minY, bw, bh); }
        }
        return best;
    }

    /// <summary>
    /// Où se trouve le nombre dans l'image (pour resserrer une zone tracée trop grande).
    /// Renvoie le rectangle du nombre en pixels de l'image, ou null.
    /// </summary>
    public static async Task<Rectangle?> LocateNumberAsync(Bitmap src, int value)
    {
        var engine = Engine;
        if (engine == null) return null;
        var digits = value.ToString();
        var scale = Math.Min(Math.Max(1.0, Math.Min(4.0, 260.0 / src.Height)), 2400.0 / src.Width);
        scale = Math.Max(1.0, scale);
        using var up = Upscale(src, scale);
        foreach (var feature in new[] { Feature.White, Feature.Luminance, Feature.BlueGreen })
        {
            var values = Measure(up, feature);
            foreach (var t in Thresholds(values, feature))
            {
                using var bin = Binarize(values, up.Width, up.Height, t);
                var lines = await RecognizeWordsAsync(engine, bin);
                foreach (var words in lines)
                {
                    var withDigits = words.Where(w => w.Text.Any(char.IsDigit)).ToList();
                    var joined = new string(string.Concat(withDigits.Select(w => w.Text)).Where(char.IsDigit).ToArray());
                    if (!joined.Contains(digits)) continue;
                    var r = withDigits.Select(w => w.Rect).Aggregate(Rectangle.Union);
                    return new Rectangle((int)(r.X / scale), (int)(r.Y / scale), Math.Max(1, (int)Math.Ceiling(r.Width / scale)), Math.Max(1, (int)Math.Ceiling(r.Height / scale)));
                }
            }
        }
        return null;
    }

    private static async Task<List<List<(string Text, Rectangle Rect)>>> RecognizeWordsAsync(OcrEngine engine, Bitmap bmp)
    {
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        using var ras = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(ras.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(ms.ToArray());
            await writer.StoreAsync();
            await writer.FlushAsync();
            writer.DetachStream();
        }
        ras.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(ras);
        using var soft = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied);
        // Un seul passage du lecteur de Windows à la fois (lecture de signature, valeur des cailloux…)
        await OcrGate.WaitAsync();
        OcrResult result;
        try { result = await engine.RecognizeAsync(soft); }
        finally { OcrGate.Release(); }
        return result.Lines.Select(l => l.Words.Select(w => (w.Text ?? "",
            new Rectangle((int)w.BoundingRect.X, (int)w.BoundingRect.Y, (int)Math.Ceiling(w.BoundingRect.Width), (int)Math.Ceiling(w.BoundingRect.Height)))).ToList()).ToList();
    }

    [GeneratedRegex(@"(?<!\d)(\d{1,3})\s?[,.]\s?(\d{3})(?!\d)")]
    private static partial Regex Separated();

    [GeneratedRegex(@"(?<!\d)(\d{4,6})(?!\d)")]
    private static partial Regex Plain();

    /// <summary>Repère « 97,170 » (ou « 97170 ») dans le texte lu.</summary>
    public static int? Parse(string text, bool badge = false)
    {
        // confusions classiques lettre / chiffre
        var t = text.Replace('O', '0').Replace('o', '0').Replace('D', '0').Replace('l', '1').Replace('I', '1').Replace('|', '1');
        var m = Separated().Match(t);
        if (m.Success && int.TryParse(m.Groups[1].Value + m.Groups[2].Value, out var n) && n >= 1000) return n;
        m = Plain().Match(t);
        if (m.Success && int.TryParse(m.Groups[1].Value, out n) && n >= 1000) return n;
        // Dans un cadre de signature, un nombre de 3 chiffres est un « 1 » perdu (« 770 » pour 7,170) : gardé pour la correction
        if (badge)
        {
            var short3 = System.Text.RegularExpressions.Regex.Match(t, @"(?<!\d)(\d)[,.]?(\d{2})(?!\d)");
            if (short3.Success && int.TryParse(short3.Groups[1].Value + short3.Groups[2].Value, out n) && n >= 100) return n;
        }
        // « 7,1 70 » : un espace lu en trop au milieu du nombre (chiffres « 1 » fins)
        var compact = System.Text.RegularExpressions.Regex.Replace(t, @"(?<=[\d,.])\s+(?=\d)", "");
        if (compact != t)
        {
            m = Separated().Match(compact);
            if (m.Success && int.TryParse(m.Groups[1].Value + m.Groups[2].Value, out n) && n >= 1000) return n;
        }
        return null;
    }
}

/// <summary>Mode diagnostic (désactivé par défaut) : garde les dernières zones lues pour comprendre une erreur.</summary>
public static class Diagnostic
{
    public static string Folder => Path.Combine(Settings.Folder, "diagnostic");
    public static bool Enabled { get; set; }
    private static string Journal => Path.Combine(Folder, "journal.txt");
    private static readonly object Gate = new();

    /// <summary>Note une étape dans journal.txt (seulement en mode diagnostic).</summary>
    public static void Log(string text)
    {
        if (!Enabled) return;
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(Journal, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}  {text}{Environment.NewLine}");
                var info = new FileInfo(Journal);
                if (info.Length > 400_000)
                {
                    var lines = File.ReadAllLines(Journal);
                    File.WriteAllLines(Journal, lines.Skip(lines.Length / 2));
                }
            }
        }
        catch { /* sans importance */ }
    }

    public static void Save(Bitmap zone)
    {
        if (!Enabled) return;
        try
        {
            Directory.CreateDirectory(Folder);
            zone.Save(Path.Combine(Folder, $"zone-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png"), ImageFormat.Png);
            Prune("zone-*.png", 40);
        }
        catch { /* sans importance */ }
    }

    /// <summary>Écran entier (réduit), avec les zones enregistrées dessinées dessus.</summary>
    public static void SaveScreen(Rectangle screen, IEnumerable<(Rectangle Zone, string Label)> zones)
    {
        if (!Enabled) return;
        try
        {
            using var full = Reader.Capture(screen);
            var scale = Math.Min(1.0, 1600.0 / Math.Max(1, full.Width));
            using var small = new Bitmap(Math.Max(1, (int)(full.Width * scale)), Math.Max(1, (int)(full.Height * scale)));
            using (var g = Graphics.FromImage(small))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(full, 0, 0, small.Width, small.Height);
                using var pen = new Pen(Color.Red, 2);
                using var font = new Font("Segoe UI", 11, FontStyle.Bold);
                foreach (var (z, label) in zones)
                {
                    var r = new Rectangle((int)((z.X - screen.X) * scale), (int)((z.Y - screen.Y) * scale), Math.Max(2, (int)(z.Width * scale)), Math.Max(2, (int)(z.Height * scale)));
                    g.DrawRectangle(pen, r);
                    g.DrawString(label, font, Brushes.Red, r.X, Math.Max(0, r.Y - 20));
                }
            }
            Directory.CreateDirectory(Folder);
            small.Save(Path.Combine(Folder, $"ecran-{DateTime.Now:yyyyMMdd-HHmmss-fff}.jpg"), ImageFormat.Jpeg);
            Prune("ecran-*.jpg", 10);
        }
        catch (Exception ex) { Log("Capture d'écran impossible : " + ex.Message); }
    }

    private static void Prune(string pattern, int keep)
    {
        foreach (var old in new DirectoryInfo(Folder).GetFiles(pattern).OrderByDescending(f => f.Name).Skip(keep))
            old.Delete();
    }

    /// <summary>Range le dossier dans « Parallax diagnostic.zip » sur le Bureau, prêt à envoyer.</summary>
    public static string? ExportToDesktop()
    {
        if (!Directory.Exists(Folder) || !Directory.EnumerateFiles(Folder).Any()) return null;
        var target = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Parallax diagnostic.zip");
        if (File.Exists(target)) File.Delete(target);
        System.IO.Compression.ZipFile.CreateFromDirectory(Folder, target);
        return target;
    }

    public static void Clear()
    {
        try
        {
            if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
        }
        catch { /* fichiers ouverts ailleurs */ }
    }
}
