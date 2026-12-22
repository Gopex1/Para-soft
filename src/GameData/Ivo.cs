using System.Numerics;

namespace ParallaxSignature.GameData;

/// <summary>Un maillage prêt à dessiner : sommets (mètres, axes du jeu : x droite, y avant, z haut) et triangles.</summary>
public sealed class Mesh
{
    public Vector3[] V = Array.Empty<Vector3>();
    public int[] I = Array.Empty<int>();          // 3 indices par triangle
    // Personnages : 8 os et 8 poids par sommet, et les noms des os (lus dans le fichier .skin voisin)
    public ushort[]? Bi;
    public byte[]? Bw;
    public string[]? Bones;

    /// <summary>Garde les triangles dont l'os principal vérifie la condition (par ex. les os du bras gauche).</summary>
    public Mesh? FilterBones(Func<string, bool> keep)
    {
        if (Bi == null || Bw == null || Bones == null) return null;
        string Main(int v)
        {
            int best = 0;
            for (int k = 1; k < 8; k++) if (Bw[v * 8 + k] > Bw[v * 8 + best]) best = k;
            var bi = Bi[v * 8 + best];
            return bi < Bones.Length ? Bones[bi] : "";
        }
        var tri = new List<int>(I.Length);
        for (int t = 0; t + 2 < I.Length; t += 3)
            if (keep(Main(I[t])) || keep(Main(I[t + 1])) || keep(Main(I[t + 2]))) { tri.Add(I[t]); tri.Add(I[t + 1]); tri.Add(I[t + 2]); }
        return new Mesh { V = V, I = tri.ToArray(), Bi = Bi, Bw = Bw, Bones = Bones };
    }

    public static Mesh Merge(IEnumerable<Mesh> parts)
    {
        var list = parts.Where(p => p != null && p.V.Length > 0).ToList();
        var m = new Mesh { V = new Vector3[list.Sum(p => p.V.Length)], I = new int[list.Sum(p => p.I.Length)] };
        int vo = 0, io = 0;
        foreach (var p in list)
        {
            Array.Copy(p.V, 0, m.V, vo, p.V.Length);
            for (int k = 0; k < p.I.Length; k++) m.I[io + k] = p.I[k] + vo;
            vo += p.V.Length; io += p.I.Length;
        }
        return m;
    }

    /// <summary>Garde seulement les triangles dont le centre vérifie la condition (par ex. le côté gauche d'une armure de bras).</summary>
    public Mesh Filter(Func<Vector3, bool> keep)
    {
        var tri = new List<int>(I.Length);
        for (int t = 0; t + 2 < I.Length; t += 3)
        {
            var c = (V[I[t]] + V[I[t + 1]] + V[I[t + 2]]) / 3f;
            if (keep(c)) { tri.Add(I[t]); tri.Add(I[t + 1]); tri.Add(I[t + 2]); }
        }
        return new Mesh { V = V, I = tri.ToArray(), Bi = Bi, Bw = Bw, Bones = Bones };
    }
}

/// <summary>
/// Décodage des modèles 3D « #ivo » de Star Citizen (.cga/.cgam, .cgf/.cgfm, .skin/.skinm).
/// Format reconstitué par Parallax : maillage dans le fichier « m », nœuds et positions dans le fichier principal.
/// </summary>
public static class Ivo
{
    private const uint SkinChunk = 0xB8757777, NodeChunk = 0x70697FDA;
    private const uint TIdx = 0xEECDC168, TVertQ = 0xB3A70D5E, TVertF = 0x91329AE9, TWeights = 0x6ECA3708;
    private static readonly HashSet<uint> Streams = new()
    { TIdx, TVertQ, TVertF, 0x38A581FE, 0xEE057252, 0x9D51C5EE, 0x9CF3F615, 0xB95E9A1B, 0x677C7B23, 0xD9EED421, 0x6ECA3708 };

    private readonly record struct Sub(ushort Mat, ushort Node, int FirstIndex, int NumIndices, int FirstVertex, int Base, int NumVertices);

    private static Dictionary<uint, long> Chunks(byte[] b)
    {
        var d = new Dictionary<uint, long>();
        if (b.Length < 16 || b[0] != (byte)'#' || b[1] != (byte)'i' || b[2] != (byte)'v' || b[3] != (byte)'o') return d;
        int n = BitConverter.ToInt32(b, 8), off = BitConverter.ToInt32(b, 12);
        for (int i = 0; i < n && off + 16 * i + 16 <= b.Length; i++)
            d[BitConverter.ToUInt32(b, off + 16 * i)] = BitConverter.ToInt64(b, off + 16 * i + 8);
        return d;
    }

    private static Vector3 V3(byte[] b, long p) => new(BitConverter.ToSingle(b, (int)p), BitConverter.ToSingle(b, (int)p + 4), BitConverter.ToSingle(b, (int)p + 8));

    /// <summary>Lit le maillage d'un fichier « m ». nodes : transformations des nœuds (fichier principal), ou null pour un .skin.</summary>
    public static Mesh? Read(byte[] meshFile, byte[]? mainFile)
    {
        var ch = Chunks(meshFile);
        if (!ch.TryGetValue(SkinChunk, out var c)) return null;
        var b = meshFile;
        int nv = BitConverter.ToInt32(b, (int)c + 8), ni = BitConverter.ToInt32(b, (int)c + 12), ns = BitConverter.ToInt32(b, (int)c + 16);
        var mn = V3(b, c + 24); var mx = V3(b, c + 36);
        var mn2 = V3(b, c + 48); var mx2 = V3(b, c + 60);
        var subs = new Sub[ns];
        for (int i = 0; i < ns; i++)
        {
            int p = (int)c + 168 + 48 * i;
            subs[i] = new Sub(BitConverter.ToUInt16(b, p), BitConverter.ToUInt16(b, p + 2), BitConverter.ToInt32(b, p + 4), BitConverter.ToInt32(b, p + 8),
                BitConverter.ToInt32(b, p + 12), BitConverter.ToInt32(b, p + 16), BitConverter.ToInt32(b, p + 20));
        }
        // Les flux de données commencent à la balise des indices (parfois après quelques octets de plus)
        int s0 = (int)c + 168 + 48 * ns;
        int pos = IndexOf(b, TIdx, s0);
        if (pos < 0) return null;
        int idxBpe = 0, idxAt = -1, vBpe = 0, vAt = -1, wAt = -1;
        while (pos + 8 <= b.Length)
        {
            uint t = BitConverter.ToUInt32(b, pos); int bpe = BitConverter.ToInt32(b, pos + 4);
            if (!Streams.Contains(t) || bpe <= 0 || bpe > 64) break;
            long cnt = t == TIdx ? ni : nv;
            if (t == TIdx) { idxBpe = bpe; idxAt = pos + 8; }
            else if ((t == TVertQ || t == TVertF) && vAt < 0) { vBpe = bpe; vAt = pos + 8; }
            else if (t == TWeights && bpe == 24 && wAt < 0) wAt = pos + 8;
            long next = pos + 8 + cnt * bpe;
            next = (next + 7) / 8 * 8;
            if (next > b.Length) break;
            pos = (int)next;
        }
        if (idxAt < 0 || vAt < 0) return null;

        // Sommets : flottants (20 octets) ou entiers 16 bits ramenés dans la boîte d'échelle
        var P = new Vector3[nv];
        var useFloat = vBpe == 20;
        bool hasNodes = mainFile != null;
        var sMin = hasNodes && (mx2 - mn2).LengthSquared() > 0 ? mn2 : mn;
        var sMax = hasNodes && (mx2 - mn2).LengthSquared() > 0 ? mx2 : mx;
        var half = Vector3.Abs(sMax - sMin) / 2f; var center = (sMax + sMin) / 2f;
        // Petits objets (armes, sacs) : les entiers sont déjà en mètres autour du centre (échelle 1) et non ramenés à la boîte.
        // On le voit à ce que leurs valeurs ne dépassent pas la demi-taille de la boîte.
        if (!useFloat)
        {
            var amax = Vector3.Zero;
            for (int i = 0; i < nv; i++)
            {
                int p = vAt + i * vBpe;
                amax = Vector3.Max(amax, Vector3.Abs(new Vector3(BitConverter.ToInt16(b, p), BitConverter.ToInt16(b, p + 2), BitConverter.ToInt16(b, p + 4)) / 32767f));
            }
            half = new Vector3(Fix(half.X, amax.X), Fix(half.Y, amax.Y), Fix(half.Z, amax.Z));
            static float Fix(float h, float a) => h < 1f && a > 0 && a <= h * 1.02f ? 1f : h;
        }
        for (int i = 0; i < nv; i++)
        {
            int p = vAt + i * vBpe;
            if (useFloat) P[i] = V3(b, p);
            else P[i] = new Vector3(BitConverter.ToInt16(b, p) / 32767f, BitConverter.ToInt16(b, p + 2) / 32767f, BitConverter.ToInt16(b, p + 4) / 32767f) * half + center;
        }

        // Nœuds (pièces placées dans le vaisseau)
        Matrix4x4[]? nodes = mainFile != null ? Nodes(mainFile) : null;
        var outV = new Vector3[nv];
        var done = new bool[nv];
        var tris = new List<int>(ni);
        foreach (var s in subs)
        {
            var m = nodes != null && s.Node < nodes.Length ? nodes[s.Node] : Matrix4x4.Identity;
            for (int k = s.FirstVertex; k < s.FirstVertex + s.NumVertices && k < nv; k++)
                if (!done[k]) { outV[k] = Vector3.Transform(P[k], m); done[k] = true; }
            for (int k = s.FirstIndex; k + 2 < s.FirstIndex + s.NumIndices && k + 2 < ni; k += 3)
            {
                int a = Idx(b, idxAt, idxBpe, k) + s.Base, bb = Idx(b, idxAt, idxBpe, k + 1) + s.Base, cc = Idx(b, idxAt, idxBpe, k + 2) + s.Base;
                if (a < nv && bb < nv && cc < nv) { tris.Add(a); tris.Add(bb); tris.Add(cc); }
            }
        }
        for (int k = 0; k < nv; k++) if (!done[k]) outV[k] = P[k];
        var mesh = new Mesh { V = outV, I = tris.ToArray() };
        // Poids des os (personnages) : 8 os (16 bits) puis 8 poids (sur 255)
        if (wAt >= 0 && wAt + (long)nv * 24 <= b.Length)
        {
            mesh.Bi = new ushort[nv * 8]; mesh.Bw = new byte[nv * 8];
            for (int i = 0; i < nv; i++)
            {
                int p = wAt + i * 24;
                for (int k = 0; k < 8; k++) { mesh.Bi[i * 8 + k] = BitConverter.ToUInt16(b, p + 2 * k); mesh.Bw[i * 8 + k] = b[p + 16 + k]; }
            }
        }
        return mesh;
    }

    private static int Idx(byte[] b, int at, int bpe, int k) => bpe == 2 ? BitConverter.ToUInt16(b, at + 2 * k) : BitConverter.ToInt32(b, at + 4 * k);

    private static int IndexOf(byte[] b, uint tag, int from)
    {
        for (int i = from; i + 4 <= b.Length; i++)
            if (BitConverter.ToUInt32(b, i) == tag) return i;
        return -1;
    }

    /// <summary>Transformations des nœuds : chaque pièce est placée par rapport à son parent.</summary>
    private static Matrix4x4[]? Nodes(byte[] b)
    {
        var ch = Chunks(b);
        if (!ch.TryGetValue(NodeChunk, out var c)) return null;
        int nn = BitConverter.ToInt32(b, (int)c + 4);
        if (nn <= 0 || nn > 100000) return null;
        var loc = new Matrix4x4[nn]; var par = new int[nn];
        for (int i = 0; i < nn; i++)
        {
            int q = (int)c + 64 + 208 * i;
            if (q + 208 > b.Length) return null;
            float F(int k) => BitConverter.ToSingle(b, q + 48 + 4 * k);
            // Matrice 3x4 (lignes) -> System.Numerics (vecteur ligne : on transpose)
            loc[i] = new Matrix4x4(F(0), F(4), F(8), 0, F(1), F(5), F(9), 0, F(2), F(6), F(10), 0, F(3), F(7), F(11), 1);
            par[i] = BitConverter.ToUInt16(b, q + 116);
        }
        var world = new Matrix4x4?[nn];
        Matrix4x4 Get(int i, int depth)
        {
            if (world[i] is { } w) return w;
            var p = par[i];
            var r = p == 0xFFFF || p >= nn || depth > 64 ? loc[i] : loc[i] * Get(p, depth + 1);
            world[i] = r;
            return r;
        }
        var res = new Matrix4x4[nn];
        for (int i = 0; i < nn; i++) res[i] = Get(i, 0);
        return res;
    }
}
