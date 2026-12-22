using System.Numerics;
using System.Text;

namespace ParallaxSignature.GameData;

/// <summary>Squelette d'un personnage, lu dans son fichier .skin (os, parent, position de repos dans le monde).</summary>
public sealed class Skeleton
{
    private const uint BoneChunk = 0xC2011111;
    public string[] Names = Array.Empty<string>();
    public int[] Parent = Array.Empty<int>();
    public Matrix4x4[] Bind = Array.Empty<Matrix4x4>();
    public Dictionary<string, int> Index = new(StringComparer.OrdinalIgnoreCase);

    public static Skeleton? Read(byte[] b)
    {
        if (b.Length < 16 || b[0] != '#' || b[1] != 'i') return null;
        int n = BitConverter.ToInt32(b, 8), off = BitConverter.ToInt32(b, 12);
        long c = -1, next = b.Length;
        var offs = new List<long>();
        for (int i = 0; i < n && off + 16 * i + 16 <= b.Length; i++)
        {
            var t = BitConverter.ToUInt32(b, off + 16 * i);
            var o = BitConverter.ToInt64(b, off + 16 * i + 8);
            offs.Add(o);
            if (t == BoneChunk) c = o;
        }
        if (c < 0) return null;
        foreach (var o in offs) if (o > c && o < next) next = o;
        int nb = BitConverter.ToInt32(b, (int)c);
        if (nb <= 0 || nb > 2000 || c + 4 + 68L * nb > b.Length) return null;
        var s = new Skeleton { Names = new string[nb], Parent = new int[nb], Bind = new Matrix4x4[nb] };
        for (int i = 0; i < nb; i++)
        {
            int p = (int)c + 4 + 68 * i;
            s.Parent[i] = BitConverter.ToInt32(b, p + 8);
            float F(int k) => BitConverter.ToSingle(b, p + 12 + 4 * k);
            var q = new Quaternion(F(7), F(8), F(9), F(10));
            s.Bind[i] = Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(q)) * Matrix4x4.CreateTranslation(F(11), F(12), F(13));
        }
        var names = Encoding.ASCII.GetString(b, (int)c + 4 + 68 * nb, (int)Math.Max(0, next - (c + 4 + 68 * nb)))
            .Split('\0', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < nb; i++)
        {
            s.Names[i] = i < names.Length ? names[i] : "";
            if (s.Names[i].Length > 0) s.Index.TryAdd(s.Names[i], i);
        }
        return s;
    }
}

/// <summary>
/// Poses du personnage : on plie le squelette (buste, bras) puis chaque sommet suit ses os selon ses poids.
/// Pose de combat : arme épaulée à deux mains, buste un peu penché et tourné, comme en jeu.
/// </summary>
public static class Pose
{
    public sealed class Params
    {
        public float Lean { get; set; } = 8;                           // buste penché vers l'avant (degrés)
        public float Twist { get; set; } = 0;                          // épaule gauche avancée (degrés)
        public float[] Butt { get; set; } = { .13f, .06f, 1.47f };     // crosse du fusil contre l'épaule droite
        public float GripLen { get; set; } = .25f;                     // de la crosse à la poignée
        public float Fore { get; set; } = .16f;                        // de la poignée à la main gauche
        public float[] Pistol { get; set; } = { .05f, .42f, 1.36f };   // pistolet tenu devant, à deux mains
    }

    private static Vector3 V(float[] f) => f is { Length: 3 } ? new(f[0], f[1], f[2]) : Vector3.Zero;
    private static Vector3 Pos(Matrix4x4 m) => m.Translation;

    private static List<int>[] Children(Skeleton s)
    {
        var ch = new List<int>[s.Parent.Length];
        for (int i = 0; i < ch.Length; i++) ch[i] = new();
        for (int i = 0; i < ch.Length; i++) if (s.Parent[i] >= 0 && s.Parent[i] < ch.Length) ch[s.Parent[i]].Add(i);
        return ch;
    }

    private static void RotateSub(Matrix4x4[] w, List<int>[] ch, int i, Matrix4x4 r, Vector3 pivot)
    {
        var m = Matrix4x4.CreateTranslation(-pivot) * r * Matrix4x4.CreateTranslation(pivot);
        var stack = new Stack<int>(); stack.Push(i);
        while (stack.Count > 0)
        {
            var j = stack.Pop();
            w[j] = w[j] * m;
            foreach (var c in ch[j]) stack.Push(c);
        }
    }

    private static Matrix4x4 Align(Vector3 a, Vector3 b)
    {
        a = Vector3.Normalize(a); b = Vector3.Normalize(b);
        var axis = Vector3.Cross(a, b);
        var len = axis.Length();
        var dot = Math.Clamp(Vector3.Dot(a, b), -1f, 1f);
        if (len < 1e-6f) return Matrix4x4.Identity;
        return Matrix4x4.CreateFromAxisAngle(axis / len, MathF.Atan2(len, dot));
    }

    /// <summary>Bras à deux os (épaule, coude) : amène la main sur la cible, le coude du côté « pole ».</summary>
    private static void TwoBone(Skeleton s, Matrix4x4[] w, List<int>[] ch, string arm, string fore, string hand, Vector3 target, Vector3 pole)
    {
        if (!s.Index.TryGetValue(arm, out var a) || !s.Index.TryGetValue(fore, out var f) || !s.Index.TryGetValue(hand, out var h)) return;
        var S = Pos(w[a]); var E0 = Pos(w[f]); var H0 = Pos(w[h]);
        float l1 = (E0 - S).Length(), l2 = (H0 - E0).Length();
        var d = target - S; var dist = Math.Min(d.Length(), l1 + l2 - 1e-3f);
        var dn = Vector3.Normalize(d);
        float x = (l1 * l1 - l2 * l2 + dist * dist) / (2 * dist);
        float hgt = MathF.Sqrt(MathF.Max(l1 * l1 - x * x, 0));
        var pn = pole - Vector3.Dot(pole, dn) * dn;
        pn = pn.LengthSquared() < 1e-8f ? Vector3.UnitZ : Vector3.Normalize(pn);
        var E = S + dn * x + pn * hgt;
        RotateSub(w, ch, a, Align(E0 - S, E - S), S);
        var E1 = Pos(w[f]); var H1 = Pos(w[h]);
        RotateSub(w, ch, f, Align(H1 - E1, S + dn * dist - E1), E1);
    }

    private static void Bend(Skeleton s, Matrix4x4[] w, List<int>[] ch, string bone, Vector3 axis, float deg)
    {
        if (!s.Index.TryGetValue(bone, out var i)) return;
        RotateSub(w, ch, i, Matrix4x4.CreateFromAxisAngle(axis, deg * MathF.PI / 180), Pos(w[i]));
    }

    /// <summary>Pose de combat. Renvoie la position de chaque os, et où tenir l'arme (poignée, direction).</summary>
    public static (Matrix4x4[] World, Vector3 Grip, Vector3 Forward) Combat(Skeleton s, Params p, bool pistol)
    {
        var w = (Matrix4x4[])s.Bind.Clone();
        var ch = Children(s);
        var fwd = Vector3.UnitY;
        Bend(s, w, ch, "Spine1", Vector3.UnitX, -(pistol ? p.Lean / 2 : p.Lean));
        Bend(s, w, ch, "Spine2", Vector3.UnitZ, pistol ? p.Twist / 4 : p.Twist);
        Vector3 grip;
        if (pistol)
        {
            grip = V(p.Pistol);
            TwoBone(s, w, ch, "RightArm", "RightForeArm", "RightHand", grip + new Vector3(0, -.03f, -.06f), new Vector3(1, 0, -1));
            TwoBone(s, w, ch, "LeftArm", "LeftForeArm", "LeftHand", grip + new Vector3(-.04f, -.01f, -.07f), new Vector3(-1, 0, -1));
        }
        else
        {
            grip = V(p.Butt) + fwd * p.GripLen;
            TwoBone(s, w, ch, "RightArm", "RightForeArm", "RightHand", grip + new Vector3(0, -.03f, -.08f), new Vector3(1, 0, -.6f));
            TwoBone(s, w, ch, "LeftArm", "LeftForeArm", "LeftHand", grip + fwd * p.Fore + new Vector3(0, 0, -.06f), new Vector3(-.2f, 0, -1));
        }
        return (w, grip, fwd);
    }

    /// <summary>Matrices de peau : repos -> pose, pour chaque os.</summary>
    public static Matrix4x4[] SkinMats(Skeleton s, Matrix4x4[] world)
    {
        var m = new Matrix4x4[world.Length];
        for (int i = 0; i < m.Length; i++)
            m[i] = Matrix4x4.Invert(s.Bind[i], out var inv) ? inv * world[i] : Matrix4x4.Identity;
        return m;
    }

    /// <summary>Déplace chaque sommet selon ses os (les os sont retrouvés par leur nom dans le squelette du corps).</summary>
    public static Mesh Apply(Mesh m, Skeleton s, Matrix4x4[] skin)
    {
        if (m.Bi == null || m.Bw == null || m.Bones == null) return m;
        var map = m.Bones.Select(n => s.Index.TryGetValue(n, out var i) ? i : -1).ToArray();
        var v = new Vector3[m.V.Length];
        for (int i = 0; i < v.Length; i++)
        {
            var acc = Vector3.Zero; float tw = 0;
            for (int k = 0; k < 8; k++)
            {
                var wgt = m.Bw[i * 8 + k];
                if (wgt == 0) continue;
                var bi = m.Bi[i * 8 + k];
                var bone = bi < map.Length ? map[bi] : -1;
                var mat = bone >= 0 && bone < skin.Length ? skin[bone] : Matrix4x4.Identity;
                acc += Vector3.Transform(m.V[i], mat) * wgt;
                tw += wgt;
            }
            v[i] = tw > 0 ? acc / tw : m.V[i];
        }
        return new Mesh { V = v, I = m.I };
    }
}
