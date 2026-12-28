using System.Collections.Concurrent;
using System.Numerics;
using System.Text.RegularExpressions;

namespace ParallaxSignature.GameData;

/// <summary>
/// Hologrammes fabriqués à partir des fichiers du jeu installés sur ce PC : rien ne sort du programme.
/// Vaisseaux et véhicules, et noms des objets. Les images restent en mémoire, jamais écrites sur le disque.
/// </summary>
public sealed class GameModels : IDisposable
{
    private readonly P4k _p4k;
    private readonly Dictionary<string, (string Path, bool Holo)> _ships = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte[]> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Mesh?> _meshes = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> ShipIds => _ships.Keys;

    private static readonly Regex Bad = new(@"_lod\d|interior|_int[_.]|door|seat|dashboard|turret|landing|gear|thruster|ramp|bed|locker|rack|elevator|hatch|cockpit|hangar|_dead|frozen|destruction|cinematic|cargolift|_lift|entrance_lift|rear_lift|\\lifts\\|_arm|module|nose|cargo|scanner|engine|claw|drone|fuelport|fuel_port|emp_|_cap_|clamp|attach|airlock|docking|plate|chaff|flare|storage|mount|canopy|countermeasures|wheel|_rear|\\kit\\|entrance|tool|roof|prison|hoplite|torpedo|mining_head|oreprocessing|refuel|salvage|intake|housing|\\weapons\\|\\dmg\\|blastshield|pod|exterior_a|emerald|star_kitten|_mk2_cargobox|lx_01|f7_mk2|tractor|grav_disk|_emp|_qed|f7c_r|f7c_s|raptor", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Dictionary<string, string> Holo = new(StringComparer.OrdinalIgnoreCase)
    {
        ["aegs_nautilus"] = "AEGS_Nautilus_holo_viewer", ["aegs_vulcan"] = "AEGS_Vulcan_holo_viewer", ["drak_kraken"] = "DRAK_Kraken_holo_viewer",
        ["banu_merchantman"] = @"BANU\Merchantman\BANU_Merchantman_Holoviewer", ["misc_endeavor"] = @"MISC\Endeavor\MISC_Endeavor_holo_viewer",
        ["misc_expanse"] = @"MISC\Expanse\MISC_Expanse_holo_viewer", ["cnou_pioneer"] = "CNOU_Pioneer_holo_viewer", ["anvl_crucible"] = "ANVL_Crucible_holo_viewer",
        ["anvl_legionnaire"] = @"ANVL\ANVL_Legionnare_fleetweek_holo_viewer", ["crus_genesis"] = @"CRUS\Genesis_Starliner\CRUS_Genesis_Starliner_holo_viewer",
        ["orig_g12a"] = "ORIG_G12A_holo_viewer", ["orig_g12"] = "ORIG_rover_holo_viewer", ["misc_fury_miru"] = @"MISC\Fury\MISC_Fury_Miru_Holo_Viewer",
        ["espr_talon_shrike"] = "ESPR_Talon_Shrike_holo_viewer", ["rsi_apollo_medivac"] = @"RSI\Apollo\RSI_Apollo_Medivac_Holoviewer",
        ["rsi_apollo_triage"] = @"RSI\Apollo\RSI_Apollo_Triage_Holoviewer"
    };

    public GameModels(string p4kPath, string? indexCache = null)
    {
        _p4k = new P4k(p4kPath, indexCache);
        var sizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in _p4k.Entries.Values)
        {
            var p = e.Path;
            var lower = p.ToLowerInvariant();
            var file = Path.GetFileName(p.Replace('\\', '/'));
            var stem = Path.GetFileNameWithoutExtension(file).ToLowerInvariant();
            if (lower.EndsWith(".cga") && (lower.StartsWith(@"data\objects\spaceships\ships\") || lower.StartsWith(@"data\objects\vehicles\"))
                && e.Size >= 1_200_000 && !Bad.IsMatch(p) && _p4k.Has(p + "m"))
            {
                if (!sizes.TryGetValue(stem, out var old) || e.Size > old) { sizes[stem] = e.Size; _ships[stem] = (p, false); }
            }
        }
        LoadNames();
        foreach (var (id, rel) in Holo)
        {
            if (_ships.ContainsKey(id)) continue;
            var p = @"Data\Objects\Spaceships\Holoviewer_Ships\" + rel + ".cgfm";
            if (_p4k.Has(p)) _ships[id] = (p, true);
        }
    }

    /* ------------------------------------------------------------------ noms du jeu */
    private readonly Dictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _shipByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly SortedSet<string> _shipNames = new(StringComparer.CurrentCultureIgnoreCase);
    /// <summary>Noms affichés des vaisseaux du jeu (liste proposée pour déclarer son vaisseau à la main).</summary>
    public IReadOnlyCollection<string> ShipNames => _shipNames;

    /// <summary>Noms affichés par le jeu (français si le jeu l'a, sinon anglais).</summary>
    private void LoadNames()
    {
        foreach (var lang in new[] { @"Data\Localization\english\global.ini", @"Data\Localization\french_(france)\global.ini" })
        {
            var d = _p4k.Read(lang);
            if (d == null) continue;
            var text = System.Text.Encoding.UTF8.GetString(d);
            foreach (var raw in text.Split('\n'))
            {
                var i = raw.IndexOf('=');
                if (i <= 0) continue;
                var key = raw[..i]; var c = key.IndexOf(','); if (c > 0) key = key[..c];
                if (!key.StartsWith("item_Name", StringComparison.OrdinalIgnoreCase) && !key.StartsWith("vehicle_Name", StringComparison.OrdinalIgnoreCase)) continue;
                key = key.Trim().TrimStart('\uFEFF');
                var val = raw[(i + 1)..].Trim();
                if (val.Length == 0 || val.StartsWith('!')) continue;      // « traduction introuvable » : on garde l'anglais
                _names[key] = val;
                if (key.StartsWith("vehicle_Name", StringComparison.OrdinalIgnoreCase) && val.Length > 0)
                {
                    _shipByName[Norm(val)] = key["vehicle_Name".Length..].TrimStart('_');
                    if (val.Length < 60 && !val.Contains('@') && !val.Contains("PLACEHOLDER", StringComparison.OrdinalIgnoreCase)) _shipNames.Add(val.Trim());
                }
            }
        }
    }

    /// <summary>
    /// Variante notée par une ou deux lettres collées au modèle : « anvl_lightning_f8c » → modèle « anvl_lightning_f8 »
    /// (F8C Lightning, dont le modèle 3D du jeu s'appelle « F8 »).
    /// </summary>
    private static bool VariantOf(string c, string id)
    {
        if (c.Length <= id.Length || !c.StartsWith(id, StringComparison.Ordinal) || !char.IsDigit(id[^1])) return false;
        var rest = c[id.Length..];
        var end = rest.IndexOf('_');
        var tag = end < 0 ? rest : rest[..end];
        return tag.Length is 1 or 2 && tag.All(char.IsLetter);
    }

    private static string Norm(string s) => Regex.Replace(s.Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_'), "_+", "_");

    /// <summary>Nom affiché d'un objet (« rrs_combat_light_arms_01_01_01 » -> « Arden-SL Arms … »).</summary>
    public string? ItemName(string itemClass)
    {
        var t = itemClass;
        while (t.Length > 0)
        {
            if (_names.TryGetValue("item_Name_" + t, out var n) || _names.TryGetValue("item_Name" + t, out n)) return n.Replace("\\n", " ").Trim();
            var i = t.LastIndexOf('_'); if (i <= 0) break; t = t[..i];
        }
        return null;
    }

    /// <summary>Hologramme du vaisseau : d'après sa classe (« DRAK_Golem_OX ») ou son nom affiché (« Golem OX »).</summary>
    public string? ShipId(string? shipClass, string? shipName)
    {
        string? Best(string c)
        {
            c = Norm(c);
            string? best = null;
            foreach (var id in _ships.Keys)
                if ((c == id || c.StartsWith(id + "_") || VariantOf(c, id)) && (best == null || id.Length > best.Length)) best = id;
            return best;
        }
        if (!string.IsNullOrWhiteSpace(shipClass) && Best(shipClass) is { } a) return a;
        if (!string.IsNullOrWhiteSpace(shipName) && _shipByName.TryGetValue(Norm(shipName), out var cls) && Best(cls) is { } b) return b;
        // Variantes dont le nom ajoute des mots (« ANVL_C8R_Pisces_Rescue » -> modèle « anvl_pisces ») :
        // on prend le modèle dont tous les mots sont dans le nom, celui qui en a le plus
        string? Tokens(string? c)
        {
            if (string.IsNullOrWhiteSpace(c)) return null;
            var have = new HashSet<string>(Norm(c).Split('_', StringSplitOptions.RemoveEmptyEntries));
            string? best = null; int bestN = 1;
            foreach (var id in _ships.Keys)
            {
                var t = id.Split('_', StringSplitOptions.RemoveEmptyEntries);
                if (t.Length > bestN && t.All(have.Contains)) { best = id; bestN = t.Length; }
            }
            return best;
        }
        return Tokens(shipClass) ?? Tokens(shipName != null && _shipByName.TryGetValue(Norm(shipName), out var c2) ? c2 : null);
    }

    /* ------------------------------------------------------------------ vaisseaux */
    public static readonly HoloRender.View Ship34 = new(560, 350, 140, 22);
    public static readonly HoloRender.View ShipTop = new(256, 256, 0, 90, .94f);

    private Mesh? ShipMesh(string id)
    {
        return _meshes.GetOrAdd("ship:" + id, _ =>
        {
            if (!_ships.TryGetValue(id, out var s)) return null;
            byte[]? mesh, main;
            if (s.Holo) { mesh = _p4k.Read(s.Path); main = _p4k.Read(s.Path[..^1]); }
            else { mesh = _p4k.Read(s.Path + "m"); main = _p4k.Read(s.Path); }
            if (mesh == null) return null;
            var m = Ivo.Read(mesh, main);
            if (m == null) return null;
            // Vaisseaux xi'an et autres dessinés « debout » : on les couche
            var mn = new Vector3(float.MaxValue); var mx = new Vector3(float.MinValue);
            foreach (var v in m.V) { mn = Vector3.Min(mn, v); mx = Vector3.Max(mx, v); }
            var ext = mx - mn;
            if (ext.Z > 1.2f * ext.Y) for (int i = 0; i < m.V.Length; i++) m.V[i] = new Vector3(m.V[i].X, -m.V[i].Z, m.V[i].Y);
            return m;
        });
    }

    /// <summary>PNG d'un vaisseau (« 34 » : vue de trois quarts, « top » : vue de dessus), ou null.</summary>
    public byte[]? Ship(string id, string view)
    {
        var key = $"ship/{id}_{view}";
        if (_cache.TryGetValue(key, out var hit)) return hit;
        var m = ShipMesh(id);
        if (m == null) return null;
        // « r045 » : vue tournante (angle en degrés), pour faire pivoter l'hologramme à la souris
        var v = view == "top" ? ShipTop
            : view.Length == 4 && view[0] == 'r' && int.TryParse(view[1..], out var yaw) && yaw >= 0 && yaw < 360 ? new HoloRender.View(520, 340, yaw, 20)
            : Ship34;
        // Vues tournantes : même cadrage pour tous les angles (taille constante)
        var frame = view.StartsWith('r') ? HoloRender.SphereFrame(m.V, v) : ((Vector3, Vector3)?)null;
        var img = HoloRender.Render(m, v, frame);
        // Vues fixes (dessus, trois-quarts) : recentrées sur la partie visible du vaisseau
        if (frame == null) img = HoloRender.Recenter(img, v.Width, v.Height);
        var png = HoloRender.Png(img, v.Width, v.Height);
        _cache[key] = png;
        return png;
    }

    public void Dispose() => _p4k.Dispose();
}
