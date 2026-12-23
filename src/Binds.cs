using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using ParallaxSignature.GameData;

namespace ParallaxSignature;

/// <summary>
/// Binds de Star Citizen : la liste des commandes (lue dans Data.p4k, en lecture seule) et les touches du joueur
/// (fichier de réglages « actionmaps.xml »). Les changements ne sont écrits que jeu fermé : sinon ils attendent
/// la fermeture du jeu (le jeu réécrit ce fichier en quittant). Une sauvegarde est faite avant chaque écriture.
/// </summary>
public static class Binds
{
    public sealed record Act(string id, string en, string fr, string kb, string js);
    public sealed record Map(string id, string en, string fr, List<Act> actions);
    public sealed record Change(string map, string action, string dev, string input);

    private static readonly object Gate = new();
    private static List<Map>? _catalog;
    private static string? _catalogKey;

    private static string BackupDir => Path.Combine(Settings.Folder, "binds-sauvegardes");
    private static string PendingPath => Path.Combine(Settings.Folder, "binds-en-attente.json");
    private static string CatalogPath => Path.Combine(Settings.Folder, "binds-catalogue.json");

    public static string? LiveFolder(string? gameLogPath)
    {
        var dir = string.IsNullOrEmpty(gameLogPath) ? null : Path.GetDirectoryName(gameLogPath);
        return dir != null && File.Exists(Path.Combine(dir, "Data.p4k")) ? dir : null;
    }

    public static string MapsPath(string live) => Path.Combine(live, "user", "client", "0", "Profiles", "default", "actionmaps.xml");

    public static bool GameRunning()
    {
        try { return Process.GetProcessesByName("StarCitizen").Length > 0; } catch { return false; }
    }

    /* Liste des commandes ---------------------------------------------------------------- */

    public static List<Map> Catalog(string live)
    {
        var p4k = Path.Combine(live, "Data.p4k");
        var fi = new FileInfo(p4k);
        var key = $"{fi.Length}|{fi.LastWriteTimeUtc.Ticks}|v1";
        lock (Gate)
        {
            if (_catalog != null && _catalogKey == key) return _catalog;
            try
            {
                if (File.Exists(CatalogPath))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(CatalogPath));
                    if (doc.RootElement.GetProperty("key").GetString() == key)
                    {
                        _catalog = JsonSerializer.Deserialize<List<Map>>(doc.RootElement.GetProperty("maps").GetRawText());
                        _catalogKey = key;
                        if (_catalog != null) return _catalog;
                    }
                }
            }
            catch { /* cache illisible : on le refait */ }

            _catalog = Build(p4k);
            _catalogKey = key;
            try { File.WriteAllText(CatalogPath, JsonSerializer.Serialize(new { key, maps = _catalog })); } catch { }
            return _catalog;
        }
    }

    private static List<Map> Build(string p4kPath)
    {
        const string Prof = @"data\libs\config\defaultprofile.xml", En = @"data\localization\english\global.ini", Fr = @"data\localization\french_(france)\global.ini";
        using var pk = new P4k(p4kPath, p => p.Equals(Prof, StringComparison.OrdinalIgnoreCase) || p.Equals(En, StringComparison.OrdinalIgnoreCase) || p.Equals(Fr, StringComparison.OrdinalIgnoreCase));
        byte[]? Get(string path) => pk.Entries.Keys.FirstOrDefault(k => k.Equals(path, StringComparison.OrdinalIgnoreCase)) is string k ? pk.Read(k) : null;
        var prof = Get(Prof) ?? throw new InvalidOperationException("liste des commandes introuvable dans les fichiers du jeu");
        var root = CryXml.Load(prof);

        var maps = root.Descendants("actionmap").ToList();
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in maps.Concat(maps.SelectMany(m => m.Elements("action"))))
            if ((string?)e.Attribute("UILabel") is string l && l.StartsWith('@')) wanted.Add(l[1..]);
        var en = Ini(Get(En), wanted);
        var fr = Ini(Get(Fr), wanted);
        string L(Dictionary<string, string> d, string? label) =>
            string.IsNullOrEmpty(label) ? "" : label.StartsWith('@') ? (d.TryGetValue(label[1..], out var v) ? v : "") : label;

        var list = new List<Map>();
        foreach (var am in maps)
        {
            var acts = new List<Act>();
            foreach (var a in am.Elements("action"))
            {
                var lab = (string?)a.Attribute("UILabel");
                if (string.IsNullOrEmpty(lab)) continue;
                var aen = L(en, lab); var afr = L(fr, lab);
                if (aen == "" && afr == "") continue;
                acts.Add(new Act((string?)a.Attribute("name") ?? "", aen, afr == "" ? aen : afr,
                    Default(a, "keyboard") is { Length: > 0 } k ? k : Default(a, "mouse"), Default(a, "joystick")));
            }
            if (acts.Count == 0) continue;
            var ml = (string?)am.Attribute("UILabel");
            var men = L(en, ml); var mfr = L(fr, ml);
            list.Add(new Map((string?)am.Attribute("name") ?? "", men == "" ? (string?)am.Attribute("name") ?? "" : men, mfr == "" ? men : mfr, acts));
        }
        return list;
    }

    private static string Default(XElement a, string dev)
    {
        var v = ((string?)a.Attribute(dev))?.Trim();
        if (!string.IsNullOrEmpty(v)) return v;
        var el = a.Element(dev);
        if (el == null) return "";
        v = ((string?)el.Attribute("input"))?.Trim();
        if (!string.IsNullOrEmpty(v)) return v;
        return el.Elements("inputdata").Select(i => ((string?)i.Attribute("input"))?.Trim()).FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? "";
    }

    private static Dictionary<string, string> Ini(byte[]? bytes, HashSet<string> wanted)
    {
        var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (bytes == null) return d;
        using var r = new StreamReader(new MemoryStream(bytes), Encoding.UTF8, true);
        string? line;
        while ((line = r.ReadLine()) != null)
        {
            var eq = line.IndexOf('=');
            if (eq <= 0) continue;
            var k = line[..eq];
            var comma = k.IndexOf(',');
            if (comma > 0) k = k[..comma];
            k = k.Trim();
            if (wanted.Contains(k) && !d.ContainsKey(k)) d[k] = line[(eq + 1)..].Trim().Replace("\\n", " ");
        }
        return d;
    }

    /* Touches du joueur ------------------------------------------------------------------- */

    public static Dictionary<string, List<string>> UserBinds(string live)
    {
        var d = new Dictionary<string, List<string>>();
        var path = MapsPath(live);
        if (!File.Exists(path)) return d;
        var doc = LoadShared(path);
        foreach (var am in doc.Descendants("actionmap"))
            foreach (var a in am.Elements("action"))
            {
                var inputs = a.Elements("rebind").Select(r => (string?)r.Attribute("input") ?? "").Where(s => s != "").ToList();
                if (inputs.Count > 0) d[$"{(string?)am.Attribute("name")}/{(string?)a.Attribute("name")}"] = inputs;
            }
        return d;
    }

    /// <summary>Joysticks connus du jeu : numéro (js1, js2…) et nom.</summary>
    public static List<(int instance, string product)> Joysticks(string live)
    {
        var list = new List<(int, string)>();
        var path = MapsPath(live);
        if (!File.Exists(path)) return list;
        foreach (var o in LoadShared(path).Descendants("options"))
            if ((string?)o.Attribute("type") == "joystick" && int.TryParse((string?)o.Attribute("instance"), out var n))
                list.Add((n, (string?)o.Attribute("Product") ?? ""));
        return list;
    }

    /// <summary>Numéro de joystick du jeu pour un périphérique « VID_xxxx&PID_yyyy » (0 si inconnu).</summary>
    public static int InstanceFor(string live, string vidPid)
    {
        var m = Regex.Match(vidPid, @"VID_([0-9A-F]{4}).*PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
        if (!m.Success) return 0;
        var guid = $"{{{m.Groups[2].Value}{m.Groups[1].Value}-0000-0000-0000-504944564944}}";
        return Joysticks(live).Where(j => j.product.Contains(guid, StringComparison.OrdinalIgnoreCase)).Select(j => j.instance).DefaultIfEmpty(0).Min();
    }

    /// <summary>Lit le fichier des touches même s'il est ouvert par le jeu.</summary>
    private static XDocument LoadShared(string path)
    {
        for (var i = 0; ; i++)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                return XDocument.Load(fs);
            }
            catch (IOException) when (i < 4) { Thread.Sleep(150); }
        }
    }

    /* Écriture ------------------------------------------------------------------------------ */

    private static readonly Regex KbInput = new(@"^kb1_([a-z0-9_]{1,24}(\+[a-z0-9_]{1,24}){0,2}| )$");
    private static readonly Regex JsInput = new(@"^js[1-8]_([a-z0-9_]{1,24}| )$");

    public static string? Validate(string live, Change c)
    {
        if (c.dev is not ("kb" or "js")) return "type de touche inconnu";
        if (c.input != "default" && !(c.dev == "kb" ? KbInput : JsInput).IsMatch(c.input)) return "touche non reconnue";
        var map = Catalog(live).FirstOrDefault(m => m.id == c.map);
        if (map == null || map.actions.All(a => a.id != c.action)) return "commande inconnue";
        return null;
    }

    /// <summary>Applique tout de suite (jeu fermé) ou met en attente. Renvoie un message pour le joueur.</summary>
    public static string Submit(string live, Change c)
    {
        if (Validate(live, c) is string err) throw new InvalidOperationException(err);
        if (GameRunning())
        {
            var pending = Pending();
            pending.RemoveAll(p => p.map == c.map && p.action == c.action && p.dev == c.dev);
            pending.Add(c);
            File.WriteAllText(PendingPath, JsonSerializer.Serialize(pending));
            return "Star Citizen est ouvert : le changement sera appliqué dès que vous quitterez le jeu.";
        }
        Write(live, new List<Change> { c });
        return "Touche enregistrée. Elle sera active au prochain lancement du jeu.";
    }

    public static List<Change> Pending()
    {
        try { return File.Exists(PendingPath) ? JsonSerializer.Deserialize<List<Change>>(File.ReadAllText(PendingPath)) ?? new() : new(); }
        catch { return new(); }
    }

    public static void ClearPending() { try { File.Delete(PendingPath); } catch { } }

    /// <summary>Applique les changements en attente si le jeu est fermé. Renvoie leur nombre.</summary>
    public static int FlushPending(string live)
    {
        var pending = Pending();
        if (pending.Count == 0 || GameRunning()) return 0;
        Write(live, pending.Where(c => Validate(live, c) == null).ToList());
        ClearPending();
        return pending.Count;
    }

    private static void Write(string live, List<Change> changes)
    {
        if (changes.Count == 0) return;
        var path = MapsPath(live);
        lock (Gate)
        {
            XDocument doc;
            if (File.Exists(path))
            {
                Backup(path);
                doc = LoadShared(path);
            }
            else
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                doc = new XDocument(new XElement("ActionMaps",
                    new XElement("ActionProfiles", new XAttribute("version", "1"), new XAttribute("optionsVersion", "2"),
                        new XAttribute("rebindVersion", "2"), new XAttribute("profileName", "default"))));
            }
            var profile = doc.Root?.Elements("ActionProfiles").FirstOrDefault(p => (string?)p.Attribute("profileName") == "default")
                          ?? doc.Root?.Elements("ActionProfiles").FirstOrDefault()
                          ?? throw new InvalidOperationException("fichier des touches du jeu illisible");

            foreach (var c in changes)
            {
                var am = profile.Elements("actionmap").FirstOrDefault(e => (string?)e.Attribute("name") == c.map);
                if (am == null) { am = new XElement("actionmap", new XAttribute("name", c.map)); profile.Add(am); }
                var a = am.Elements("action").FirstOrDefault(e => (string?)e.Attribute("name") == c.action);
                if (a == null) { a = new XElement("action", new XAttribute("name", c.action)); am.Add(a); }
                var prefix = c.dev == "kb" ? "kb" : "js";
                a.Elements("rebind").Where(r => ((string?)r.Attribute("input") ?? "").StartsWith(prefix)).Remove();
                if (c.input != "default") a.Add(new XElement("rebind", new XAttribute("input", c.input)));
                if (!a.Elements().Any()) a.Remove();
                if (!am.Elements().Any()) am.Remove();
            }

            // Fichier protégé en lecture seule par le joueur : on retire la protection le temps d'écrire, puis on la remet
            var readOnly = File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly);
            if (readOnly) File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
            var tmp = path + ".parallax-tmp";
            var settings = new XmlWriterSettings { OmitXmlDeclaration = true, Indent = true, IndentChars = " ", Encoding = new UTF8Encoding(false) };
            foreach (var t in doc.DescendantNodes().OfType<XText>().Where(t => string.IsNullOrWhiteSpace(t.Value)).ToList()) t.Remove();
            try
            {
                using (var w = XmlWriter.Create(tmp, settings)) doc.Save(w);
                File.WriteAllText(tmp, File.ReadAllText(tmp).Replace(" />", "/>") + Environment.NewLine, new UTF8Encoding(false));   // même mise en forme que le jeu
                File.Move(tmp, path, true);
            }
            finally
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
                if (readOnly) try { File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly); } catch { }
            }
        }
    }

    /* Sauvegardes ---------------------------------------------------------------------------- */

    private static void Backup(string path)
    {
        Directory.CreateDirectory(BackupDir);
        var first = Path.Combine(BackupDir, "actionmaps-origine.xml");
        if (!File.Exists(first)) CopyPlain(path, first);
        var stamp = Path.Combine(BackupDir, $"actionmaps-{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.xml");
        if (!File.Exists(stamp)) CopyPlain(path, stamp);   // plusieurs changements dans la même seconde : une seule sauvegarde suffit
        foreach (var old in Directory.GetFiles(BackupDir, "actionmaps-20*.xml").OrderByDescending(f => f).Skip(20))
            try { File.Delete(old); } catch { }
    }

    /// <summary>Copie sans reprendre la protection « lecture seule » de l'original.</summary>
    private static void CopyPlain(string from, string to)
    {
        using var src = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var dst = new FileStream(to, FileMode.Create, FileAccess.Write);
        src.CopyTo(dst);
    }

    public static List<string> Backups()
    {
        if (!Directory.Exists(BackupDir)) return new();
        return Directory.GetFiles(BackupDir, "actionmaps-*.xml").Select(Path.GetFileName).OfType<string>()
            .OrderByDescending(f => f == "actionmaps-origine.xml" ? "0" : f).ToList();
    }

    public static string Restore(string live, string name)
    {
        if (!Regex.IsMatch(name, @"^actionmaps-[0-9a-z_-]+\.xml$")) throw new InvalidOperationException("sauvegarde inconnue");
        var src = Path.Combine(BackupDir, name);
        if (!File.Exists(src)) throw new InvalidOperationException("sauvegarde introuvable");
        if (GameRunning()) throw new InvalidOperationException("quittez d’abord Star Citizen pour restaurer une sauvegarde");
        var path = MapsPath(live);
        if (File.Exists(path)) Backup(path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var readOnly = File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly);
        if (readOnly) File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.ReadOnly);
        File.WriteAllBytes(path, File.ReadAllBytes(src));
        if (readOnly) File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.ReadOnly);
        ClearPending();
        return "Sauvegarde restaurée : vos touches sont revenues à cet état.";
    }
}
