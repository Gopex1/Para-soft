using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace ParallaxSignature;

public sealed record ReadResult(int? Value, int Votes, int Tries, Bitmap? Preview);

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

    private static async Task<string> RecognizeLinesAsync(OcrEngine engine, Bitmap bmp)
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
        var result = await engine.RecognizeAsync(soft);
        return string.Join("\n", result.Lines.Select(l => l.Text));
    }

    /// <summary>Copie d'une partie de l'écran (en mémoire uniquement).</summary>
    public static Bitmap Capture(Rectangle r)
    {
        var bmp = new Bitmap(Math.Max(1, r.Width), Math.Max(1, r.Height), PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(bmp);
        g.CopyFromScreen(r.X, r.Y, 0, 0, r.Size, CopyPixelOperation.SourceCopy);
        return bmp;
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

    public static async Task<ReadResult> ReadImagesAsync(IEnumerable<Bitmap> sources, Func<int, bool>? plausible = null)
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
                    var value = Parse(await RecognizeAsync(engine, bin));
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

        Bitmap? preview = null;
        foreach (var (img, val) in images)
        {
            if (preview == null && result.HasValue && val.HasValue && val.Value.ToString().EndsWith(result.Value.ToString())) preview = img;
            else img.Dispose();
        }
        return new ReadResult(result, best.Value, reads.Count, preview);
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
        var result = await engine.RecognizeAsync(soft);
        return result.Text ?? "";
    }

    [GeneratedRegex(@"(?<!\d)(\d{1,3})\s?[,.]\s?(\d{3})(?!\d)")]
    private static partial Regex Separated();

    [GeneratedRegex(@"(?<!\d)(\d{4,6})(?!\d)")]
    private static partial Regex Plain();

    /// <summary>Repère « 97,170 » (ou « 97170 ») dans le texte lu.</summary>
    public static int? Parse(string text)
    {
        // confusions classiques lettre / chiffre
        var t = text.Replace('O', '0').Replace('o', '0').Replace('D', '0').Replace('l', '1').Replace('I', '1').Replace('|', '1');
        var m = Separated().Match(t);
        if (m.Success && int.TryParse(m.Groups[1].Value + m.Groups[2].Value, out var n) && n >= 1000) return n;
        m = Plain().Match(t);
        if (m.Success && int.TryParse(m.Groups[1].Value, out n) && n >= 1000) return n;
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
