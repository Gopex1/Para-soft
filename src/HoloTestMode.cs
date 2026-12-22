using System.Text;
using System.Text.Json;
using ParallaxSignature.GameData;

namespace ParallaxSignature;

/// <summary>
/// Mode test des hologrammes, réservé à la direction : dessine le personnage équipé sous plusieurs angles dans
/// « Téléchargements\Parallax test hologrammes », et recommence dès que le fichier de réglages « tune.json » change.
/// </summary>
public static class HoloTestMode
{
    private static System.Threading.Timer? _timer;
    private static string? _last;
    private static bool _busy;

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "Parallax test hologrammes");

    public static bool Active => _timer != null;

    public static void Start(Func<IReadOnlyDictionary<string, string>> equipment)
    {
        if (_timer != null) return;
        Directory.CreateDirectory(Folder);
        GameModels.DrawGear = true;
        _last = null;
        _timer = new System.Threading.Timer(_ => Tick(equipment), null, 500, 2000);
    }

    public static void Stop()
    {
        _timer?.Dispose();
        _timer = null;
        GameModels.DrawGear = false;
        GameModels.Tune = new();
        HoloStore.Models?.ClearCharacters();
    }

    private static void Tick(Func<IReadOnlyDictionary<string, string>> equipment)
    {
        if (_busy) return;
        var gm = HoloStore.Models;
        if (gm == null) return;
        _busy = true;
        try
        {
            var tunePath = Path.Combine(Folder, "tune.json");
            var text = File.Exists(tunePath) ? File.ReadAllText(tunePath) : "{}";
            if (text == _last) return;
            _last = text;
            var tune = JsonSerializer.Deserialize<GameModels.HoloTune>(text, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new();
            GameModels.Tune = tune;
            gm.ClearCharacters();

            var info = new StringBuilder();
            var props = gm.PropNames.OrderBy(n => n).ToList();
            string? Pick(params string[] want)
            {
                foreach (var w in want) { var hit = props.FirstOrDefault(p => p.Contains(w, StringComparison.OrdinalIgnoreCase)); if (hit != null) return hit; }
                return null;
            }
            var kit = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in equipment()) kit[kv.Key] = kv.Value;
            if (tune.Kit != null) foreach (var kv in tune.Kit) kit[kv.Key] = kv.Value;
            if (!kit.ContainsKey("weapon_attach_hand_right")) kit["weapon_attach_hand_right"] = Pick("behr_rifle_ballistic_01", "rifle") ?? "";
            if (!kit.ContainsKey("wep_stocked_2")) kit["wep_stocked_2"] = Pick("ksar_lmg", "lmg", "sniper") ?? "";
            if (!kit.ContainsKey("wep_sidearm")) kit["wep_sidearm"] = Pick("klwe_pistol_energy_01", "pistol") ?? "";
            if (!kit.ContainsKey("backpack")) kit["backpack"] = Pick("backpack") ?? "";

            info.AppendLine("Réglages : " + JsonSerializer.Serialize(tune));
            info.AppendLine("Repères : " + gm.Landmarks());
            info.AppendLine("Couleurs : vert = arme en main, orange = dos 1, jaune = dos 2, rose = hanche, rouge = sac");
            foreach (var kv in kit.OrderBy(k => k.Key))
            {
                var model = gm.ItemModel(kv.Value);
                info.AppendLine($"{kv.Key} = {kv.Value} -> {model ?? "AUCUN MODÈLE"}");
            }
            foreach (var (name, view) in new[] { ("face", new HoloRender.View(420, 620, 180, 4, .92f)), ("profil", new HoloRender.View(420, 620, 90, 4, .92f)),
                                                  ("dos", new HoloRender.View(420, 620, 0, 4, .92f)), ("trois-quarts", new HoloRender.View(420, 620, 140, 12, .92f)) })
            {
                var notes = name == "face" ? new List<string>() : null;
                var png = gm.CharacterView(kit, view, notes);
                if (png != null) File.WriteAllBytes(Path.Combine(Folder, $"perso_{name}.png"), png);
                if (notes != null) foreach (var l in notes) info.AppendLine(l);
            }
            // Chaque objet seul, et ses fichiers bruts, pour comprendre un modèle mal lu
            var views = new[] { ("face", new HoloRender.View(360, 360, 180, 0, .9f)), ("cote", new HoloRender.View(360, 360, 90, 0, .9f)), ("dessus", new HoloRender.View(360, 360, 0, 90, .9f)) };
            foreach (var kv in kit.Where(k => k.Key is "backpack" or "weapon_attach_hand_right" or "wep_stocked_3" or "wep_sidearm"))
            {
                var model = gm.ItemModel(kv.Value);
                if (model == null)
                {
                    var tok = string.Join("_", kv.Value.Split('_').Take(2));
                    info.AppendLine($"  modèles proches de {tok} : " + string.Join(", ", gm.SkinNames.Concat(props).Where(n => n.Contains(tok, StringComparison.OrdinalIgnoreCase)).Take(30)));
                    continue;
                }
                foreach (var (vn, v) in views)
                {
                    var png = gm.ItemView(kv.Value, v);
                    if (png != null) File.WriteAllBytes(Path.Combine(Folder, $"objet_{kv.Key}_{vn}.png"), png);
                }
                var raw = Path.Combine(Folder, "brut"); Directory.CreateDirectory(raw);
                foreach (var f in new[] { model, model.EndsWith("m", StringComparison.OrdinalIgnoreCase) ? model[..^1] : null })
                    if (f != null && gm.Raw(f) is { } bytes) File.WriteAllBytes(Path.Combine(raw, Path.GetFileName(f)), bytes);
            }
            // Squelette et corps de base, pour préparer les poses (fichiers bruts, restent dans ce dossier)
            var rawBody = Path.Combine(Folder, "brut");
            Directory.CreateDirectory(rawBody);
            foreach (var f in gm.BodyFiles())
                if (gm.Raw(f) is { } bytes) File.WriteAllBytes(Path.Combine(rawBody, Path.GetFileName(f)), bytes);
            var c = gm.Character(kit);
            if (c != null) File.WriteAllBytes(Path.Combine(Folder, "perso_programme.png"), c.Value.Base);
            info.AppendLine();
            info.AppendLine("Modèles d'armes et de sacs trouvés :");
            foreach (var p in props) info.AppendLine(p);
            File.WriteAllText(Path.Combine(Folder, "infos.txt"), info.ToString());
            File.WriteAllText(Path.Combine(Folder, "fini.txt"), DateTime.Now.ToString("HH:mm:ss"));
        }
        catch (Exception ex) { try { File.WriteAllText(Path.Combine(Folder, "erreur.txt"), ex.ToString()); } catch { } }
        finally { _busy = false; }
    }
}
