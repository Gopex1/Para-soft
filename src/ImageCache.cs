using System.Security.Cryptography;
using System.Text;

namespace ParallaxSignature;

/// <summary>
/// Images des ressources (celles du site : image choisie par la direction, sinon celle d'UEX).
/// Gardées en mémoire et dans %AppData%\ParallaxSignature\images pour ne les télécharger qu'une fois.
/// </summary>
public static class ImageCache
{
    private static readonly Dictionary<string, Bitmap?> Memory = new();
    private static readonly Dictionary<string, Task<Bitmap?>> Pending = new();
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private static string Folder => Path.Combine(Settings.Folder, "images");

    static ImageCache() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("ParallaxSignature");

    /// <summary>Image déjà prête (sinon null, et le téléchargement est lancé).</summary>
    public static Bitmap? TryGet(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        lock (Memory) if (Memory.TryGetValue(url, out var bmp)) return bmp;
        _ = GetAsync(url);
        return null;
    }

    public static Task<Bitmap?> GetAsync(string url)
    {
        lock (Memory)
        {
            if (Memory.TryGetValue(url, out var bmp)) return Task.FromResult(bmp);
            if (Pending.TryGetValue(url, out var t)) return t;
            var task = LoadAsync(url);
            Pending[url] = task;
            return task;
        }
    }

    private static async Task<Bitmap?> LoadAsync(string url)
    {
        Bitmap? result = null;
        try
        {
            var file = Path.Combine(Folder, Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(url))) + ".img");
            byte[] bytes;
            if (File.Exists(file) && DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < TimeSpan.FromDays(14))
                bytes = await File.ReadAllBytesAsync(file);
            else
            {
                bytes = await Http.GetByteArrayAsync(url);
                Directory.CreateDirectory(Folder);
                await File.WriteAllBytesAsync(file, bytes);
            }
            using var ms = new MemoryStream(bytes);
            using var img = Image.FromStream(ms);   // PNG / JPEG (le WebP n'est pas lu par Windows Forms)
            result = Square(img, 128);
        }
        catch { /* image absente ou format non lu : on affiche sans image */ }
        lock (Memory)
        {
            Memory[url] = result;
            Pending.Remove(url);
        }
        return result;
    }

    /// <summary>Image recadrée au centre en carré, pour un affichage net en petit.</summary>
    private static Bitmap Square(Image img, int size)
    {
        var side = Math.Min(img.Width, img.Height);
        var src = new Rectangle((img.Width - side) / 2, (img.Height - side) / 2, side, side);
        var bmp = new Bitmap(size, size);
        using var g = Graphics.FromImage(bmp);
        g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
        g.DrawImage(img, new Rectangle(0, 0, size, size), src, GraphicsUnit.Pixel);
        return bmp;
    }
}
