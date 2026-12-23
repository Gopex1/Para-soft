using System.Text;
using System.Xml.Linq;

namespace ParallaxSignature.GameData;

/// <summary>
/// Lit les fichiers XML du jeu enregistrés au format binaire « CryXmlB » (ou du XML texte ordinaire).
/// </summary>
public static class CryXml
{
    public static XElement Load(byte[] b)
    {
        if (b.Length < 8 || Encoding.ASCII.GetString(b, 0, 7) != "CryXmlB")
            return XElement.Parse(Encoding.UTF8.GetString(b).TrimStart('\uFEFF'));

        uint U(int o) => BitConverter.ToUInt32(b, o);
        var nodeOff = (int)U(12); var nodeCount = (int)U(16);
        var attrOff = (int)U(20);
        var childOff = (int)U(28);
        var strOff = (int)U(36);

        string S(uint o)
        {
            var start = strOff + (int)o;
            var end = Array.IndexOf(b, (byte)0, start);
            if (end < 0) end = b.Length;
            return Encoding.UTF8.GetString(b, start, end - start);
        }

        var els = new XElement[nodeCount];
        var kids = new (int count, int first)[nodeCount];
        for (var i = 0; i < nodeCount; i++)
        {
            var o = nodeOff + i * 28;
            var tag = S(U(o));
            var na = BitConverter.ToUInt16(b, o + 8);
            var nc = BitConverter.ToUInt16(b, o + 10);
            var fa = BitConverter.ToInt32(b, o + 16);
            var fc = BitConverter.ToInt32(b, o + 20);
            var e = new XElement(XmlName(tag));
            for (var a = 0; a < na; a++)
            {
                var ao = attrOff + (fa + a) * 8;
                var key = XmlName(S(U(ao)));
                if (e.Attribute(key) == null) e.SetAttributeValue(key, S(U(ao + 4)));
            }
            els[i] = e;
            kids[i] = (nc, fc);
        }
        for (var i = 0; i < nodeCount; i++)
            for (var c = 0; c < kids[i].count; c++)
            {
                var j = BitConverter.ToInt32(b, childOff + (kids[i].first + c) * 4);
                if (j > 0 && j < nodeCount && els[j].Parent == null) els[i].Add(els[j]);
            }
        return els[0];
    }

    private static string XmlName(string s)
    {
        if (string.IsNullOrEmpty(s)) return "_";
        var sb = new StringBuilder(s.Length);
        foreach (var ch in s) sb.Append(char.IsLetterOrDigit(ch) || ch is '_' or '-' or '.' ? ch : '_');
        if (!char.IsLetter(sb[0]) && sb[0] != '_') sb.Insert(0, '_');
        return sb.ToString();
    }
}
