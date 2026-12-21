using System.Collections.Concurrent;
using System.Numerics;
using System.Text.RegularExpressions;

namespace ParallaxSignature.GameData;

/// <summary>
/// Hologrammes fabriqués à partir des fichiers du jeu installés sur ce PC (accord de CIG : rien ne sort du programme).
/// Vaisseaux, véhicules, personnage et équipement. Les images restent en mémoire, jamais écrites sur le disque.
/// </summary>
public sealed class GameModels : IDisposable
{
    private readonly P4k _p4k;
    private readonly Dictionary<string, (string Path, bool Holo)> _ships = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _skins = new(StringComparer.OrdinalIgnoreCase);     // nom -> .skinm
    private readonly Dictionary<string, string> _props = new(StringComparer.OrdinalIgnoreCase);     // sacs, armes -> .cgam/.cgfm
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
            else if (lower.EndsWith(".skinm") && lower.StartsWith(@"data\objects\characters\human\") && !lower.Contains("_lod"))
                _skins[stem] = p;
            else if ((lower.EndsWith(".cgam") || lower.EndsWith(".cgfm")) && (lower.StartsWith(@"data\objects\characters\human\backpack\") || lower.StartsWith(@"data\objects\fps_weapons\")) && !lower.Contains("_lod"))
                _props[stem] = p;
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
                if (key.StartsWith("vehicle_Name", StringComparison.OrdinalIgnoreCase) && val.Length > 0) _shipByName[Norm(val)] = key["vehicle_Name".Length..].TrimStart('_');
            }
        }
    }

    private static string Norm(string s) => Regex.Replace(s.Trim().ToLowerInvariant().Replace('-', '_').Replace(' ', '_'), "_+", "_");

    /// <summary>Nom affiché d'un objet (« rrs_combat_light_arms_01_01_01 » -> « Arden-SL Arms … »).</summary>
    public string? ItemName(string itemClass)
    {
        var t = itemClass;
        while (t.Length > 0)
        {
            if (_names.TryGetValue("item_Name_" + t, out var n) || _names.TryGetValue("item_Name" + t, out n)) return n;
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
                if ((c == id || c.StartsWith(id + "_")) && (best == null || id.Length > best.Length)) best = id;
            return best;
        }
        if (!string.IsNullOrWhiteSpace(shipClass) && Best(shipClass) is { } a) return a;
        if (!string.IsNullOrWhiteSpace(shipName) && _shipByName.TryGetValue(Norm(shipName), out var cls) && Best(cls) is { } b) return b;
        return null;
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
        var v = view == "top" ? ShipTop : Ship34;
        var png = HoloRender.Png(HoloRender.Render(m, v), v.Width, v.Height);
        _cache[key] = png;
        return png;
    }

    /* ------------------------------------------------------------------ personnage */
    public static readonly HoloRender.View Body = new(300, 520, 180, 4, .92f);
    public static readonly string[] Zones = { "head", "torso", "leftArm", "rightArm", "leftLeg", "rightLeg" };
    private const string BodyDir = @"Data\Objects\Characters\Human\male_v7\body\";

    private Mesh? Skin(string path) => _meshes.GetOrAdd("skin:" + path, _ =>
    {
        var d = _p4k.Read(path);
        return d == null ? null : Ivo.Read(d, null);
    });

    private Mesh? Prop(string path) => _meshes.GetOrAdd("prop:" + path, _ =>
    {
        var d = _p4k.Read(path);
        return d == null ? null : Ivo.Read(d, _p4k.Read(path[..^1]));
    });

    /// <summary>Modèle d'un objet porté (« rrs_combat_light_arms_01_01_01 » -> m_rrs_combat_light_arms_01.skinm).</summary>
    public string? ItemModel(string itemClass)
    {
        var t = itemClass.ToLowerInvariant();
        while (t.Length > 0)
        {
            if (_skins.TryGetValue("m_" + t, out var p) || _skins.TryGetValue(t, out p)) return p;
            if (_props.TryGetValue(t, out p)) return p;
            var i = t.LastIndexOf('_');
            if (i <= 0) break;
            t = t[..i];
        }
        return null;
    }

    private Mesh? Item(string itemClass)
    {
        var p = ItemModel(itemClass);
        if (p == null) return null;
        return p.EndsWith(".skinm", StringComparison.OrdinalIgnoreCase) ? Skin(p) : Prop(p);
    }

    /// <summary>
    /// Personnage avec son équipement. kit : emplacement -> objet (Armor_Helmet, Armor_Torso, Armor_Arms, Armor_Legs,
    /// Armor_Undersuit, backpack). Renvoie l'image de base et un masque par zone de blessure.
    /// </summary>
    public (byte[] Base, Dictionary<string, byte[]> Zones)? Character(IReadOnlyDictionary<string, string> kit)
    {
        var key = "char/" + string.Join("|", kit.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value));
        if (_cache.TryGetValue(key + "/base", out var cached))
            return (cached, Zones.ToDictionary(z => z, z => _cache.TryGetValue($"{key}/{z}", out var zz) ? zz : Array.Empty<byte>()));

        Mesh? Get(string slot) => kit.TryGetValue(slot, out var it) && !string.IsNullOrWhiteSpace(it) ? Item(it) : null;
        var body = Skin(BodyDir + "m_body.skinm");
        var head = Skin(@"Data\Objects\Characters\Human\heads\male\npc\male16\male16_t0_head.skinm");
        if (body == null) return null;
        var helmet = Get("Armor_Helmet"); var torso = Get("Armor_Torso"); var arms = Get("Armor_Arms");
        var legs = Get("Armor_Legs"); var under = Get("Armor_Undersuit"); var pack = Get("backpack");

        // Le sac à dos s'accroche à un os du squelette (pas encore lu) : il n'est pas dessiné pour l'instant
        var parts = new List<Mesh?> { helmet ?? head, under ?? body, torso, arms, legs };
        var all = Mesh.Merge(parts.Where(p => p != null)!);
        var frame = HoloRender.Frame(Mesh.Merge(new[] { body, head }.Where(p => p != null)!).V, Body);
        // Cadre un peu élargi pour les armures volumineuses
        var pad = (frame.Max - frame.Min) * .06f;
        frame = (frame.Min - pad, frame.Max + pad);
        var basePng = HoloRender.Png(HoloRender.Render(all, Body, frame), Body.Width, Body.Height);
        _cache[key + "/base"] = basePng;

        // Zones : la pièce d'armure qui couvre la zone, sinon la partie du corps
        Mesh? Part(string z)
        {
            Mesh? bodyPart(string f) => Skin(BodyDir + @"anatomy\" + f);
            var src = under ?? body;
            return z switch
            {
                "head" => helmet ?? head,
                "torso" => torso != null ? Mesh.Merge(new[] { torso, bodyPart("m_body_Torso.skinm") }.Where(p => p != null)!) : bodyPart("m_body_Torso.skinm"),
                "leftArm" => Both(arms?.Filter(c => c.X < -.05f && c.Z > 1.0f), bodyPart("m_body_armL.skinm")),
                "rightArm" => Both(arms?.Filter(c => c.X > .05f && c.Z > 1.0f), bodyPart("m_body_armR.skinm")),
                "leftLeg" => Both(legs?.Filter(c => c.X < 0 && c.Z < 1.1f), bodyPart("m_body_legL.skinm")),
                "rightLeg" => Both(legs?.Filter(c => c.X > 0 && c.Z < 1.1f), bodyPart("m_body_legR.skinm")),
                _ => null
            };
        }
        static Mesh? Both(Mesh? a, Mesh? b) => a == null ? b : b == null ? a : Mesh.Merge(new[] { a, b });
        var zones = new Dictionary<string, byte[]>();
        foreach (var z in Zones)
        {
            var pm = Part(z);
            var png = pm == null ? Array.Empty<byte>() : HoloRender.Png(HoloRender.Mask(HoloRender.Render(pm, Body, frame)), Body.Width, Body.Height);
            _cache[$"{key}/{z}"] = png;
            zones[z] = png;
        }
        return (basePng, zones);
    }

    public void Dispose() => _p4k.Dispose();
}
