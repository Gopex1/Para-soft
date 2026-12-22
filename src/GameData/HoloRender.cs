using System.IO.Compression;
using System.Numerics;

namespace ParallaxSignature.GameData;

/// <summary>Dessine un maillage en hologramme bleu (image RGBA avec transparence), entièrement en mémoire.</summary>
public static class HoloRender
{
    public readonly record struct View(int Width, int Height, float YawDeg, float PitchDeg, float Margin = 0.88f);

    /// <summary>Axes du jeu (x droite, y avant, z haut) vers axes d'affichage (x droite, y haut, z vers l'écran).</summary>
    private static Vector3 ToView(Vector3 g) => new(g.X, g.Z, -g.Y);

    private static Matrix4x4 Rot(float yawDeg, float pitchDeg)
    {
        float y = yawDeg * MathF.PI / 180f, p = pitchDeg * MathF.PI / 180f;
        float cy = MathF.Cos(y), sy = MathF.Sin(y), cp = MathF.Cos(p), sp = MathF.Sin(p);
        // R = Rx * Ry (vecteurs colonnes), écrit ici pour des vecteurs lignes (transposée)
        var ry = new Matrix4x4(cy, 0, -sy, 0, 0, 1, 0, 0, sy, 0, cy, 0, 0, 0, 0, 1);
        var rx = new Matrix4x4(1, 0, 0, 0, 0, cp, sp, 0, 0, -sp, cp, 0, 0, 0, 0, 1);
        return ry * rx;
    }

    /// <summary>Cadrage commun : boîte (en vue) d'un ensemble de sommets.</summary>
    public static (Vector3 Min, Vector3 Max) Frame(Vector3[] v, View view)
    {
        var r = Rot(view.YawDeg, view.PitchDeg);
        var mn = new Vector3(float.MaxValue); var mx = new Vector3(float.MinValue);
        foreach (var g in v) { var q = Vector3.Transform(ToView(g), r); mn = Vector3.Min(mn, q); mx = Vector3.Max(mx, q); }
        return (mn, mx);
    }

    /// <summary>
    /// Cadrage fixe quelle que soit l'orientation : une sphère autour du modèle, pour que le vaisseau garde la même taille
    /// quand il tourne.
    /// </summary>
    public static (Vector3 Min, Vector3 Max) SphereFrame(Vector3[] v, View view)
    {
        var mn = new Vector3(float.MaxValue); var mx = new Vector3(float.MinValue);
        foreach (var g in v) { mn = Vector3.Min(mn, g); mx = Vector3.Max(mx, g); }
        var c = (mn + mx) / 2; float r = 0;
        foreach (var g in v) r = MathF.Max(r, (g - c).Length());
        var q = Vector3.Transform(ToView(c), Rot(view.YawDeg, view.PitchDeg));
        var half = new Vector3(r, r * view.Height / view.Width, r);
        return (q - half, q + half);
    }

    /// <summary>Image RGBA (W×H×4). frame : cadrage imposé (pour superposer plusieurs couches), sinon celui du maillage.</summary>
    public static byte[] Render(Mesh m, View view, (Vector3 Min, Vector3 Max)? frame = null, (byte R, byte G, byte B)? color = null)
    {
        int W = view.Width, H = view.Height, ss = 2, w = W * ss, h = H * ss;
        var col = color ?? ((byte)92, (byte)200, (byte)255);
        var r = Rot(view.YawDeg, view.PitchDeg);
        var P = new Vector3[m.V.Length];
        for (int i = 0; i < P.Length; i++) P[i] = Vector3.Transform(ToView(m.V[i]), r);
        var (mn, mx) = frame ?? Frame(m.V, view);
        float sx = mx.X - mn.X, sy = mx.Y - mn.Y;
        if (sx <= 0 || sy <= 0) return new byte[W * H * 4];
        float sc = MathF.Min(w * view.Margin / sx, h * view.Margin / sy);
        float ox = w / 2f - (mn.X + mx.X) / 2f * sc, oy = h / 2f + (mn.Y + mx.Y) / 2f * sc;
        var S = new Vector3[P.Length];
        for (int i = 0; i < P.Length; i++) S[i] = new Vector3(P[i].X * sc + ox, oy - P[i].Y * sc, P[i].Z);

        // Tampon de profondeur + numéro du triangle visible
        var z = new float[w * h]; Array.Fill(z, float.MinValue);
        var fid = new int[w * h]; Array.Fill(fid, -1);
        int nt = m.I.Length / 3;
        var nrm = new Vector3[nt];
        for (int t = 0; t < nt; t++)
        {
            int ia = m.I[3 * t], ib = m.I[3 * t + 1], ic = m.I[3 * t + 2];
            var n = Vector3.Cross(P[ib] - P[ia], P[ic] - P[ia]);
            var l = n.Length(); nrm[t] = l > 1e-12f ? n / l : Vector3.UnitZ;
            Vector3 a = S[ia], b = S[ib], c = S[ic];
            float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            if (MathF.Abs(area) < 1e-12f) continue;
            float ia1 = 1f / area;
            int x0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X)))), x1 = Math.Min(w - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
            int y0 = Math.Max(0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y)))), y1 = Math.Min(h - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));
            for (int y = y0; y <= y1; y++)
            {
                float py = y + .5f;
                for (int x = x0; x <= x1; x++)
                {
                    float px = x + .5f;
                    float w0 = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) * ia1;
                    float w1 = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) * ia1;
                    float w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    float zz = w0 * a.Z + w1 * b.Z + w2 * c.Z;
                    int k = y * w + x;
                    if (zz > z[k]) { z[k] = zz; fid[k] = t; }
                }
            }
        }

        // Ombrage : bords plus lumineux (effet de Fresnel), arêtes et contour
        var light = Vector3.Normalize(new Vector3(-.3f, .6f, .75f));
        var img = new float[w * h];
        for (int k = 0; k < w * h; k++)
        {
            int t = fid[k]; if (t < 0) continue;
            var n = nrm[t];
            float fres = MathF.Pow(1 - MathF.Abs(n.Z), 1.4f);
            float lt = Math.Clamp(Vector3.Dot(n, light), 0, 1);
            float e = 0;
            int x = k % w, y = k / w;
            int kr = y * w + (x + 1) % w, kd = ((y + 1) % h) * w + x;
            if (fid[kr] >= 0) e = MathF.Max(e, 1 - Vector3.Dot(n, nrm[fid[kr]]));
            else e = MathF.Max(e, 1);
            if (fid[kd] >= 0) e = MathF.Max(e, 1 - Vector3.Dot(n, nrm[fid[kd]]));
            else e = MathF.Max(e, 1);
            img[k] = .10f + .55f * fres + .18f * lt + Math.Clamp(e * 1.6f, 0, 1) * .55f;
        }
        // Contour extérieur (pixel vide à côté d'un pixel plein)
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int k = y * w + x; if (fid[k] >= 0) continue;
                bool edge = false;
                for (int dy = -1; dy <= 1 && !edge; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int xx = x + dx, yy = y + dy;
                        if (xx >= 0 && yy >= 0 && xx < w && yy < h && fid[yy * w + xx] >= 0) { edge = true; break; }
                    }
                if (edge) img[k] = 1;
            }

        // Réduction (anticrénelage), lignes de balayage
        var small = new float[W * H];
        for (int y = 0; y < H; y++)
        {
            float scan = y % 3 == 0 ? .88f : 1f;
            for (int x = 0; x < W; x++)
            {
                float s = 0;
                for (int dy = 0; dy < ss; dy++) for (int dx = 0; dx < ss; dx++) s += Math.Min(1f, img[(y * ss + dy) * w + x * ss + dx]);
                small[y * W + x] = s / (ss * ss) * scan;
            }
        }
        // Halo : flou large calculé au quart de la taille
        int qw = Math.Max(1, W / 4), qh = Math.Max(1, H / 4);
        var q = new float[qw * qh];
        for (int y = 0; y < qh; y++)
            for (int x = 0; x < qw; x++)
            {
                float s = 0; int c = 0;
                for (int dy = 0; dy < 4; dy++) for (int dx = 0; dx < 4; dx++)
                {
                    int xx = x * 4 + dx, yy = y * 4 + dy;
                    if (xx < W && yy < H) { s += small[yy * W + xx]; c++; }
                }
                q[y * qw + x] = c > 0 ? s / c : 0;
            }
        q = Blur(q, qw, qh, 3f);
        var rgba = new byte[W * H * 4];
        for (int y = 0; y < H; y++)
            for (int x = 0; x < W; x++)
            {
                float gx = Math.Clamp((x + .5f) / 4f - .5f, 0, qw - 1), gy = Math.Clamp((y + .5f) / 4f - .5f, 0, qh - 1);
                int x0 = (int)gx, y0 = (int)gy, x1 = Math.Min(qw - 1, x0 + 1), y1 = Math.Min(qh - 1, y0 + 1);
                float fx = gx - x0, fy = gy - y0;
                float glow = (q[y0 * qw + x0] * (1 - fx) + q[y0 * qw + x1] * fx) * (1 - fy) + (q[y1 * qw + x0] * (1 - fx) + q[y1 * qw + x1] * fx) * fy;
                float v = small[y * W + x];
                float a = Math.Clamp(v + glow * .8f, 0, 1);
                float core = Math.Clamp(v * 1.2f - .6f, 0, 1);
                int k = (y * W + x) * 4;
                rgba[k] = (byte)(col.Item1 + (255 - col.Item1) * core);
                rgba[k + 1] = (byte)(col.Item2 + (255 - col.Item2) * core);
                rgba[k + 2] = (byte)(col.Item3 + (255 - col.Item3) * core);
                rgba[k + 3] = (byte)(a * 255);
            }
        return rgba;
    }

    private static float[] Blur(float[] src, int w, int h, float sigma)
    {
        int rad = (int)MathF.Ceiling(sigma * 3);
        var ker = new float[2 * rad + 1]; float sum = 0;
        for (int i = -rad; i <= rad; i++) { ker[i + rad] = MathF.Exp(-i * i / (2 * sigma * sigma)); sum += ker[i + rad]; }
        for (int i = 0; i < ker.Length; i++) ker[i] /= sum;
        var tmp = new float[w * h]; var dst = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float s = 0;
                for (int i = -rad; i <= rad; i++) s += src[y * w + Math.Clamp(x + i, 0, w - 1)] * ker[i + rad];
                tmp[y * w + x] = s;
            }
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float s = 0;
                for (int i = -rad; i <= rad; i++) s += tmp[Math.Clamp(y + i, 0, h - 1) * w + x] * ker[i + rad];
                dst[y * w + x] = s;
            }
        return dst;
    }

    /// <summary>Masque blanc (alpha seulement) : pour colorer une zone par-dessus l'hologramme.</summary>
    /// <summary>Recentre l'image sur ce qui est vraiment visible (des pièces lointaines ou invisibles décalent le cadrage).</summary>
    public static byte[] Recenter(byte[] rgba, int w, int h)
    {
        int x0 = w, y0 = h, x1 = -1, y1 = -1;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                if (rgba[(y * w + x) * 4 + 3] > 24) { if (x < x0) x0 = x; if (x > x1) x1 = x; if (y < y0) y0 = y; if (y > y1) y1 = y; }
        if (x1 < 0) return rgba;
        int dx = (w - 1 - x1 - x0) / 2, dy = (h - 1 - y1 - y0) / 2;
        if (dx == 0 && dy == 0) return rgba;
        var o = new byte[rgba.Length];
        for (int y = 0; y < h; y++)
        {
            int sy = y - dy;
            if (sy < 0 || sy >= h) continue;
            for (int x = 0; x < w; x++)
            {
                int sx = x - dx;
                if (sx < 0 || sx >= w) continue;
                Buffer.BlockCopy(rgba, (sy * w + sx) * 4, o, (y * w + x) * 4, 4);
            }
        }
        return o;
    }

    public static byte[] Mask(byte[] rgba)
    {
        var o = new byte[rgba.Length];
        for (int k = 0; k < rgba.Length; k += 4) { o[k] = o[k + 1] = o[k + 2] = 255; o[k + 3] = (byte)Math.Min(255, rgba[k + 3] * 2); }
        return o;
    }

    /// <summary>Encodage PNG (RGBA 8 bits) sans dépendance à Windows.</summary>
    public static byte[] Png(byte[] rgba, int w, int h)
    {
        using var ms = new MemoryStream();
        ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
        void Chunk(string type, byte[] data)
        {
            var len = BitConverter.GetBytes(data.Length); Array.Reverse(len); ms.Write(len);
            var t = System.Text.Encoding.ASCII.GetBytes(type);
            ms.Write(t); ms.Write(data);
            var crc = Crc(t, data); var cb = BitConverter.GetBytes(crc); Array.Reverse(cb); ms.Write(cb);
        }
        var ihdr = new byte[13];
        var bw = BitConverter.GetBytes(w); Array.Reverse(bw); Array.Copy(bw, 0, ihdr, 0, 4);
        var bh = BitConverter.GetBytes(h); Array.Reverse(bh); Array.Copy(bh, 0, ihdr, 4, 4);
        ihdr[8] = 8; ihdr[9] = 6;
        Chunk("IHDR", ihdr);
        var raw = new byte[(w * 4 + 1) * h];
        for (int y = 0; y < h; y++) { raw[y * (w * 4 + 1)] = 0; Buffer.BlockCopy(rgba, y * w * 4, raw, y * (w * 4 + 1) + 1, w * 4); }
        using (var zs = new MemoryStream())
        {
            using (var z = new ZLibStream(zs, CompressionLevel.Fastest, true)) z.Write(raw);
            Chunk("IDAT", zs.ToArray());
        }
        Chunk("IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    private static uint[]? _crc;
    private static uint Crc(byte[] a, byte[] b)
    {
        if (_crc == null)
        {
            _crc = new uint[256];
            for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; _crc[n] = c; }
        }
        uint r = 0xFFFFFFFF;
        foreach (var x in a) r = _crc[(r ^ x) & 0xFF] ^ (r >> 8);
        foreach (var x in b) r = _crc[(r ^ x) & 0xFF] ^ (r >> 8);
        return r ^ 0xFFFFFFFF;
    }
}
