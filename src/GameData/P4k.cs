using System.IO.Compression;
using System.Text;

namespace ParallaxSignature.GameData;

/// <summary>
/// Lecture seule de l'archive du jeu (Data.p4k, un ZIP64). On ne garde la liste que des fichiers utiles
/// (modèles des vaisseaux, des véhicules et des personnages), et on ne lit un fichier qu'au moment de s'en servir.
/// Rien n'est écrit ni modifié dans le dossier du jeu.
/// </summary>
public sealed class P4k : IDisposable
{
    public sealed record Entry(string Path, ushort Method, long CompSize, long Size, long Offset);

    private readonly FileStream _fs;
    private readonly object _lock = new();
    public Dictionary<string, Entry> Entries { get; } = new(StringComparer.OrdinalIgnoreCase);
    public string FilePath { get; }

    /// <summary>Dossiers gardés dans l'index (le reste de l'archive est ignoré).</summary>
    public static readonly string[] Keep =
    {
        @"data\objects\spaceships\ships\", @"data\objects\spaceships\holoviewer_ships\", @"data\objects\vehicles\",
        @"data\localization\english\global.ini", @"data\localization\french_(france)\global.ini"
    };

    private readonly Func<string, bool>? _filter;

    /// <summary>Index d'un autre choix de fichiers (sans cache), par ex. pour les polices.</summary>
    public P4k(string path, Func<string, bool> filter)
    {
        FilePath = path;
        _filter = filter;
        _fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.RandomAccess);
        ReadCentralDirectory();
    }

    public P4k(string path, string? cacheFile = null)
    {
        FilePath = path;
        _fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.RandomAccess);
        var stamp = $"{_fs.Length}|{File.GetLastWriteTimeUtc(path).Ticks}|v3";
        if (cacheFile != null && TryLoadCache(cacheFile, stamp)) return;
        ReadCentralDirectory();
        if (cacheFile != null) SaveCache(cacheFile, stamp);
    }

    private static bool Wanted(string p)
    {
        foreach (var k in Keep) if (p.StartsWith(k, StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private void ReadCentralDirectory()
    {
        // Fin de l'archive : localisateur ZIP64 puis en-tête ZIP64 de fin
        var len = _fs.Length;
        var tailLen = (int)Math.Min(len, 65536 + 22 + 20);
        var tail = new byte[tailLen];
        _fs.Seek(len - tailLen, SeekOrigin.Begin);
        _fs.ReadExactly(tail);
        int loc = -1;
        for (int i = tailLen - 20; i >= 0; i--)
            if (tail[i] == 0x50 && tail[i + 1] == 0x4B && tail[i + 2] == 0x06 && tail[i + 3] == 0x07) { loc = i; break; }
        if (loc < 0) throw new InvalidDataException("Data.p4k : fin d'archive introuvable");
        var z64 = BitConverter.ToInt64(tail, loc + 8);
        var hdr = new byte[56];
        _fs.Seek(z64, SeekOrigin.Begin);
        _fs.ReadExactly(hdr);
        if (BitConverter.ToUInt32(hdr, 0) != 0x06064B50) throw new InvalidDataException("Data.p4k : en-tête ZIP64 invalide");
        var cdSize = BitConverter.ToInt64(hdr, 40);
        var cdOff = BitConverter.ToInt64(hdr, 48);

        // Lecture du répertoire par blocs (il pèse plusieurs centaines de Mo : on ne le garde jamais en entier)
        _fs.Seek(cdOff, SeekOrigin.Begin);
        var buf = new byte[8 << 20];
        int have = 0;
        long consumed = 0;
        var name = new StringBuilder();
        while (consumed < cdSize)
        {
            if (have < 46 + 65535 * 3)
            {
                var want = (int)Math.Min(buf.Length - have, cdSize - consumed - have);
                if (want > 0) { var r = _fs.Read(buf, have, want); have += r; }
            }
            int p = 0;
            while (p + 46 <= have)
            {
                if (BitConverter.ToUInt32(buf, p) != 0x02014B50) { consumed = cdSize; break; }
                var method = BitConverter.ToUInt16(buf, p + 10);
                long csize = BitConverter.ToUInt32(buf, p + 20), usize = BitConverter.ToUInt32(buf, p + 24);
                int nl = BitConverter.ToUInt16(buf, p + 28), el = BitConverter.ToUInt16(buf, p + 30), cl = BitConverter.ToUInt16(buf, p + 32);
                long off = BitConverter.ToUInt32(buf, p + 42);
                var total = 46 + nl + el + cl;
                if (p + total > have) break;
                var path = Encoding.UTF8.GetString(buf, p + 46, nl);
                if (_filter?.Invoke(path) ?? Wanted(path))
                {
                    // Champ ZIP64 (0x0001) : tailles et position réelles
                    int q = p + 46 + nl, end = q + el;
                    while (q + 4 <= end)
                    {
                        int id = BitConverter.ToUInt16(buf, q), hl = BitConverter.ToUInt16(buf, q + 2);
                        if (id == 1)
                        {
                            int k = q + 4, ke = Math.Min(q + 4 + hl, end);
                            if (usize == 0xFFFFFFFF && k + 8 <= ke) { usize = BitConverter.ToInt64(buf, k); k += 8; }
                            if (csize == 0xFFFFFFFF && k + 8 <= ke) { csize = BitConverter.ToInt64(buf, k); k += 8; }
                            if (off == 0xFFFFFFFF && k + 8 <= ke) { off = BitConverter.ToInt64(buf, k); }
                        }
                        q += 4 + hl;
                    }
                    Entries[path] = new Entry(path, method, csize, usize, off);
                }
                p += total;
                consumed += total;
            }
            if (p == 0 && have >= 46) break;
            Buffer.BlockCopy(buf, p, buf, 0, have - p);
            have -= p;
            if (have == 0 && consumed < cdSize && _fs.Position >= _fs.Length) break;
        }
    }

    private bool TryLoadCache(string file, string stamp)
    {
        try
        {
            if (!File.Exists(file)) return false;
            using var br = new BinaryReader(new GZipStream(File.OpenRead(file), CompressionMode.Decompress), Encoding.UTF8);
            if (br.ReadString() != stamp) return false;
            var n = br.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var e = new Entry(br.ReadString(), br.ReadUInt16(), br.ReadInt64(), br.ReadInt64(), br.ReadInt64());
                Entries[e.Path] = e;
            }
            return Entries.Count > 0;
        }
        catch { Entries.Clear(); return false; }
    }

    private void SaveCache(string file, string stamp)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var bw = new BinaryWriter(new GZipStream(File.Create(file), CompressionLevel.Fastest), Encoding.UTF8);
            bw.Write(stamp);
            bw.Write(Entries.Count);
            foreach (var e in Entries.Values) { bw.Write(e.Path); bw.Write(e.Method); bw.Write(e.CompSize); bw.Write(e.Size); bw.Write(e.Offset); }
        }
        catch { /* le cache n'est qu'une accélération */ }
    }

    public bool Has(string path) => Entries.ContainsKey(path);

    /// <summary>Contenu d'un fichier de l'archive (décompressé en mémoire).</summary>
    /// <summary>Explique pourquoi un fichier ne peut pas être lu (diagnostic).</summary>
    public string Why(string path)
    {
        if (!Entries.TryGetValue(path, out var e)) return "absent de l'index";
        var h = new byte[30];
        lock (_lock) { _fs.Seek(e.Offset, SeekOrigin.Begin); _fs.ReadExactly(h); }
        return $"méthode {e.Method}, en-tête {BitConverter.ToUInt32(h, 0):X8}, méthode locale {BitConverter.ToUInt16(h, 8)}, drapeaux {BitConverter.ToUInt16(h, 6):X4}";
    }

    public byte[]? Read(string path)
    {
        if (!Entries.TryGetValue(path, out var e)) return null;
        byte[] comp;
        lock (_lock)
        {
            var h = new byte[30];
            _fs.Seek(e.Offset, SeekOrigin.Begin);
            _fs.ReadExactly(h);
            if (BitConverter.ToUInt32(h, 0) != 0x04034B50) return null;
            int nl = BitConverter.ToUInt16(h, 26), el = BitConverter.ToUInt16(h, 28);
            _fs.Seek(e.Offset + 30 + nl + el, SeekOrigin.Begin);
            comp = new byte[e.CompSize];
            _fs.ReadExactly(comp);
        }
        switch (e.Method)
        {
            case 0: return comp;
            case 8:
                {
                    using var ds = new DeflateStream(new MemoryStream(comp), CompressionMode.Decompress);
                    var o = new byte[e.Size];
                    ds.ReadExactly(o);
                    return o;
                }
            case 100:
                {
                    using var d = new ZstdSharp.Decompressor();
                    var o = new byte[e.Size];
                    var n = d.Unwrap(comp, o, 0);
                    return n == o.Length ? o : o.AsSpan(0, n).ToArray();
                }
            default: return null;
        }
    }

    public void Dispose() => _fs.Dispose();
}
