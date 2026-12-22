using System.Collections.Concurrent;
using System.Numerics;
using System.Text.RegularExpressions;

namespace ParallaxSignature.GameData;

/// <summary>
/// Hologrammes fabriqués à partir des fichiers du jeu installés sur ce PC : rien ne sort du programme.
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
        var m = d == null ? null : Ivo.Read(d, null);
        // Noms des os de ce modèle (fichier .skin voisin), pour le plier avec le squelette du corps
        if (m != null && path.EndsWith("m", StringComparison.OrdinalIgnoreCase) && _p4k.Read(path[..^1]) is { } sk)
            m.Bones = Skeleton.Read(sk)?.Names;
        return m;
    });

    private Skeleton? _skel;
    private bool _skelTried;
    private Skeleton? Skel
    {
        get
        {
            if (!_skelTried) { _skelTried = true; if (_p4k.Read(BodyDir + "m_body.skin") is { } b) _skel = Skeleton.Read(b); }
            return _skel;
        }
    }

    private static Mesh Move(Mesh m, Matrix4x4 t) => new() { V = m.V.Select(v => Vector3.Transform(v, t)).ToArray(), I = m.I };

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

    /* ------------------------------------------------- accroche des armes et du sac */
    /// <summary>Réglages de l'accroche (lisibles depuis un fichier en mode test, pour les ajuster sans recompiler).</summary>
    public sealed class HoloTune
    {
        public float RightSign { get; set; } = 1;           // côté de la main droite sur l'axe x du modèle
        public float FaceSign { get; set; } = 1;            // le personnage regarde vers y * FaceSign
        public string WeaponFwd { get; set; } = "+y";       // axe du canon dans les modèles d'armes
        public string WeaponUp { get; set; } = "+z";
        public float[] Hand { get; set; } = { 0, 0, 0 };    // décalages (mètres, repère du personnage)
        public float[] Back { get; set; } = { 0, 0, .06f };
        public float[] Hip { get; set; } = { 0, 0, 0 };
        public float[] Pack { get; set; } = { 0, 0, .17f };
        public float BackAngle { get; set; } = 180;         // armes du dos : verticales, canon vers le bas (comme en jeu)
        public float HandPitch { get; set; } = 0;           // canon vers le bas (degrés) pour l'arme en main
        public bool PackMove { get; set; } = true;          // false : le sac garde la position de son modèle
        public string PackUp { get; set; } = "+y";          // axe du modèle de sac qui monte le long du dos
        public string PackOut { get; set; } = "+z";         // axe du modèle de sac qui s'éloigne du dos
        public Dictionary<string, string>? Kit { get; set; } // équipement imposé (mode test)
        public bool PoseOn { get; set; } = true;            // position de combat quand une arme est en main
        public Pose.Params Combat { get; set; } = new();
    }
    public static HoloTune Tune { get; set; } = new();
    /// <summary>Armes et sac dessinés seulement en mode test (direction), tant que l'accroche n'est pas validée.</summary>
    public static bool DrawGear { get; set; }

    /// <summary>Emplacements dessinés sur l'hologramme (le reste : chargeurs, medpens… est ignoré).</summary>
    public static readonly HashSet<string> DrawnPorts = new(StringComparer.OrdinalIgnoreCase)
    { "Armor_Helmet", "Armor_Torso", "Armor_Arms", "Armor_Legs", "Armor_Undersuit", "backpack", "weapon_attach_hand_right", "wep_stocked_2", "wep_stocked_3", "wep_sidearm" };

    public IEnumerable<string> PropNames => _props.Keys;
    public IEnumerable<string> SkinNames => _skins.Keys;
    /// <summary>Fichiers du squelette et du corps de base (mode test, pour préparer les poses).</summary>
    public IEnumerable<string> BodyFiles() => _p4k.Entries.Keys.Where(k => k.StartsWith(BodyDir, StringComparison.OrdinalIgnoreCase)
        && !k[BodyDir.Length..].Contains('\\') && (k.EndsWith(".chr", StringComparison.OrdinalIgnoreCase) || k.EndsWith(".chrparams", StringComparison.OrdinalIgnoreCase)
        || k.EndsWith("m_body.skin", StringComparison.OrdinalIgnoreCase) || k.EndsWith("m_body.skinm", StringComparison.OrdinalIgnoreCase))).Take(12);
    /// <summary>Fichier brut du jeu (mode test seulement, pour comprendre un modèle mal lu).</summary>
    public byte[]? Raw(string path) => _p4k.Read(path);
    /// <summary>Un objet seul, tel que lu (mode test).</summary>
    public byte[]? ItemView(string itemClass, HoloRender.View view)
    {
        var m = Item(itemClass);
        if (m == null || m.V.Length == 0) return null;
        return HoloRender.Png(HoloRender.Render(m, view), view.Width, view.Height);
    }

    private static Vector3 Axis(string a)
    {
        var sgn = a.StartsWith('-') ? -1f : 1f;
        return char.ToLowerInvariant(a[^1]) switch { 'x' => new(sgn, 0, 0), 'y' => new(0, sgn, 0), _ => new(0, 0, sgn) };
    }
    private static Vector3 V3(float[] f) => f is { Length: 3 } ? new(f[0], f[1], f[2]) : Vector3.Zero;
    private static (Vector3 Min, Vector3 Max) Box(Vector3[] v)
    {
        var mn = new Vector3(float.MaxValue); var mx = new Vector3(float.MinValue);
        foreach (var p in v) { mn = Vector3.Min(mn, p); mx = Vector3.Max(mx, p); }
        return (mn, mx);
    }

    /// <summary>Tourne et place un objet : ses axes (avant, haut) deviennent (fwd, up), son point « anchor » va en « pos ».</summary>
    private static Mesh Place(Mesh m, Vector3 fLoc, Vector3 uLoc, Vector3 fwd, Vector3 up, Vector3 anchor, Vector3 pos)
    {
        fwd = Vector3.Normalize(fwd); up = Vector3.Normalize(up - Vector3.Dot(up, fwd) * fwd);
        var sLoc = Vector3.Cross(fLoc, uLoc); var side = Vector3.Cross(fwd, up);
        var v = new Vector3[m.V.Length];
        for (int i = 0; i < v.Length; i++)
        {
            var q = m.V[i] - anchor;
            v[i] = pos + fwd * Vector3.Dot(q, fLoc) + up * Vector3.Dot(q, uLoc) + side * Vector3.Dot(q, sLoc);
        }
        return new Mesh { V = v, I = m.I };
    }

    /// <summary>Repères lus sur le corps (pose en T) : main droite, dos, hanche droite.</summary>
    public (Vector3 Hand, Vector3 Back, Vector3 Hip, float Height)? Landmarks()
    {
        var body = Skin(BodyDir + "m_body.skinm");
        if (body == null) return null;
        var t = Tune; var (mn, mx) = Box(body.V); var H = mx.Z;
        var arm = body.V.Where(p => p.Z > .7f * H && p.Z < .92f * H && p.X * t.RightSign > 0).ToArray();
        var far = arm.Max(p => p.X * t.RightSign);
        var tips = arm.Where(p => p.X * t.RightSign > far - .09f).ToArray();
        var hand = tips.Aggregate(Vector3.Zero, (a, p) => a + p) / Math.Max(1, tips.Length);
        var chest = body.V.Where(p => p.Z > .68f * H && p.Z < .80f * H && Math.Abs(p.X) < .16f).ToArray();
        var backY = -t.FaceSign > 0 ? chest.Max(p => p.Y) : chest.Min(p => p.Y);
        var back = new Vector3(0, backY, .74f * H);
        var hips = body.V.Where(p => p.Z > .50f * H && p.Z < .56f * H && p.X * t.RightSign > 0).ToArray();
        var hip = new Vector3(hips.Max(p => p.X * t.RightSign) * t.RightSign, hips.Average(p => p.Y), .53f * H);
        return (hand, back, hip, H);
    }

    /// <summary>Le personnage complet (corps ou combinaison, armures, sac, armes accrochées).</summary>
    private (Mesh All, Mesh? Body, Mesh? Head, Mesh? Helmet, Mesh? Torso, Mesh? Arms, Mesh? Legs, Mesh? Under, List<(string Slot, Mesh M)> Items, Func<Mesh?, Mesh?> Posed)? Build(IReadOnlyDictionary<string, string> kit)
    {
        Mesh? Get(string slot) => kit.TryGetValue(slot, out var it) && !string.IsNullOrWhiteSpace(it) ? Item(it) : null;
        var body = Skin(BodyDir + "m_body.skinm");
        var head = Skin(@"Data\Objects\Characters\Human\heads\male\npc\male16\male16_t0_head.skinm");
        if (body == null) return null;
        var helmet = Get("Armor_Helmet"); var torso = Get("Armor_Torso"); var arms = Get("Armor_Arms");
        var legs = Get("Armor_Legs"); var under = Get("Armor_Undersuit");
        // Arme en main : le personnage passe en position de combat (squelette plié, chaque pièce suit ses os)
        var inHand = DrawGear ? Get("weapon_attach_hand_right") : null;
        kit.TryGetValue("weapon_attach_hand_right", out var handCls);
        var pistol = handCls?.Contains("pistol", StringComparison.OrdinalIgnoreCase) == true;
        Matrix4x4[]? skin = null; Vector3 grip = default, gripFwd = Vector3.UnitY;
        var sk = Skel;
        if (inHand != null && Tune.PoseOn && sk != null)
        {
            var (world, g, f) = Pose.Combat(sk, Tune.Combat, pistol);
            skin = Pose.SkinMats(sk, world); grip = g; gripFwd = f;
        }
        Mesh? Posed(Mesh? m) => m == null || skin == null || sk == null ? m : Pose.Apply(m, sk, skin);
        Matrix4x4 BoneMove(string bone) => skin != null && sk != null && sk.Index.TryGetValue(bone, out var bi) ? skin[bi] : Matrix4x4.Identity;
        var parts = new List<Mesh?> { Posed(helmet ?? head), Posed(under ?? body), Posed(torso), Posed(arms), Posed(legs) };
        var items = new List<(string Slot, Mesh M)>();
        void Add(string slot, Mesh m) { parts.Add(m); items.Add((slot, m)); }

        var lm = Landmarks();
        if (DrawGear && lm is var (hand, back, hip, H))
        {
            var t = Tune;
            var face = new Vector3(0, t.FaceSign, 0); var outward = new Vector3(t.RightSign, 0, 0);
            var wf = Axis(t.WeaponFwd); var wu = Axis(t.WeaponUp);
            var backY = back.Y;   // surface où s'appuient les armes du dos (le dos, ou l'extérieur du sac)
            // Sac à dos : contre le dos, à hauteur des omoplates
            if (Get("backpack") is { } pack)
            {
                if (!t.PackMove) Add("backpack", pack);
                else
                {
                    // Le sac est tourné pour que son « haut » monte le long du dos et son « dehors » parte vers l'arrière
                    var outW = new Vector3(0, -t.FaceSign, 0);
                    var turned = Place(pack, Axis(t.PackOut), Axis(t.PackUp), outW, Vector3.UnitZ, Vector3.Zero, Vector3.Zero);
                    var (pm, px) = Box(turned.V);
                    var depth = px.Y - pm.Y;
                    var anchor = new Vector3((pm.X + px.X) / 2, t.FaceSign > 0 ? px.Y : pm.Y, (pm.Z + px.Z) / 2);
                    var to = back + new Vector3(0, -t.FaceSign * .02f, -.02f * H) + V3(t.Pack);
                    var packed = new Mesh { V = turned.V.Select(p => p - anchor + to).ToArray(), I = turned.I };
                    Add("backpack", Move(packed, BoneMove("Spine3")));
                    var (qm, qx) = Box(packed.V);
                    backY = t.FaceSign > 0 ? qm.Y : qx.Y;
                }
            }
            // Arme en main : canon vers l'avant, poignée dans la main
            if (inHand != null)
            {
                if (skin != null) Add("weapon_attach_hand_right", Place(inHand, wf, wu, gripFwd, Vector3.UnitZ, Vector3.Zero, grip + V3(t.Hand)));
                else
                {
                    var pitch = t.HandPitch * MathF.PI / 180;
                    var fwd = face * MathF.Cos(pitch) - Vector3.UnitZ * MathF.Sin(pitch);
                    Add("weapon_attach_hand_right", Place(inHand, wf, wu, fwd, Vector3.UnitZ, Vector3.Zero, hand + V3(t.Hand)));
                }
            }
            // Armes dans le dos : en diagonale, crosse en bas
            // Le journal ne note pas quand une arme quitte le dos : si c'est la même que celle en main, on ne la dessine qu'en main
            foreach (var (slot, mirror) in new[] { ("wep_stocked_2", 1f), ("wep_stocked_3", -1f) })
                if (!(kit.TryGetValue(slot, out var sc) && string.Equals(sc, handCls, StringComparison.OrdinalIgnoreCase)) && Get(slot) is { } w)
                {
                    var (wm, wx) = Box(w.V);
                    var a = t.BackAngle * MathF.PI / 180;
                    var dir = new Vector3(mirror * MathF.Sin(a), 0, MathF.Cos(a));
                    var thick = Vector3.Dot(wx - wm, Vector3.Abs(wu));   // épaisseur de l'arme contre le dos
                    var to = new Vector3(0, backY - t.FaceSign * (thick / 2 + .02f), back.Z) + V3(t.Back) * new Vector3(mirror, 1, 1);
                    Add(slot, Move(Place(w, wf, wu, dir, -face, (wm + wx) / 2, to), BoneMove("Spine3")));
                }
            // Arme de poing : à la hanche, canon vers le bas
            if (Get("wep_sidearm") is { } side)
            {
                var (sm, sx) = Box(side.V);
                Add("wep_sidearm", Place(side, wf, wu, -Vector3.UnitZ, face, (sm + sx) / 2, hip + outward * .06f + V3(t.Hip)));
            }
        }
        return (Mesh.Merge(parts.Where(p => p != null)!), body, head, helmet, torso, arms, legs, under, items, Posed);
    }

    /// <summary>Le personnage vu sous un autre angle (mode test) : chaque objet accroché a sa couleur, et sa boîte est notée.</summary>
    public byte[]? CharacterView(IReadOnlyDictionary<string, string> kit, HoloRender.View view, List<string>? notes = null)
    {
        var b = Build(kit);
        if (b == null) return null;
        var f = HoloRender.Frame(b.Value.All.V, view);
        var pad = (f.Max - f.Min) * .04f;
        var frame = (f.Min - pad, f.Max + pad);
        var img = HoloRender.Render(b.Value.All, view, frame);
        var col = new Dictionary<string, (byte, byte, byte)>
        {
            ["weapon_attach_hand_right"] = (80, 255, 120), ["wep_stocked_2"] = (255, 160, 40), ["wep_stocked_3"] = (255, 240, 60),
            ["wep_sidearm"] = (255, 80, 220), ["backpack"] = (255, 70, 70)
        };
        foreach (var (slot, m) in b.Value.Items)
        {
            var layer = HoloRender.Render(m, view, frame, col.TryGetValue(slot, out var c) ? c : ((byte)255, (byte)255, (byte)255));
            for (int i = 0; i < img.Length; i += 4)
            {
                var a = layer[i + 3] / 255f;
                if (a <= 0) continue;
                for (int k = 0; k < 3; k++) img[i + k] = (byte)(layer[i + k] * a + img[i + k] * (1 - a));
                img[i + 3] = Math.Max(img[i + 3], layer[i + 3]);
            }
            if (notes != null) { var (mn, mx) = Box(m.V); notes.Add($"{slot} : boîte {mn} -> {mx}"); }
        }
        return HoloRender.Png(img, view.Width, view.Height);
    }

    public void ClearCharacters()
    {
        foreach (var k in _cache.Keys.Where(k => k.StartsWith("char/", StringComparison.OrdinalIgnoreCase)).ToList()) _cache.TryRemove(k, out _);
    }

    /// <summary>
    /// Personnage avec son équipement. kit : emplacement -> objet (armures, sac, armes). Renvoie l'image de base et un masque par zone de blessure.
    /// </summary>
    public (byte[] Base, Dictionary<string, byte[]> Zones)? Character(IReadOnlyDictionary<string, string> kit)
    {
        kit = kit.Where(k => DrawnPorts.Contains(k.Key)).ToDictionary(k => k.Key, k => k.Value, StringComparer.OrdinalIgnoreCase);
        var key = "char/" + string.Join("|", kit.OrderBy(k => k.Key).Select(k => k.Key + "=" + k.Value));
        if (_cache.TryGetValue(key + "/base", out var cached))
            return (cached, Zones.ToDictionary(z => z, z => _cache.TryGetValue($"{key}/{z}", out var zz) ? zz : Array.Empty<byte>()));

        var b = Build(kit);
        if (b == null) return null;
        var (all, body, head, helmet, torso, arms, legs, under, _, posed) = b.Value;
        var frame = HoloRender.Frame(all.V, Body);
        var pad = (frame.Max - frame.Min) * .04f;
        frame = (frame.Min - pad, frame.Max + pad);
        var basePng = HoloRender.Png(HoloRender.Render(all, Body, frame), Body.Width, Body.Height);
        _cache[key + "/base"] = basePng;

        // Zones : la pièce d'armure qui couvre la zone, sinon la partie du corps
        Mesh? Part(string z)
        {
            Mesh? bodyPart(string f) => Skin(BodyDir + @"anatomy\" + f);
            // Le côté vient des os (fiable même bras pliés) ; à défaut, de la position
            static bool Arm(string n, string side) => n.StartsWith(side) && (n.Contains("Arm") || n.Contains("Hand") || n.Contains("Shoulder"));
            static bool Leg(string n, string side) => n.StartsWith(side) && (n.Contains("Leg") || n.Contains("Foot") || n.Contains("Toe") || n.Contains("Glut") || n.Contains("Thigh"));
            Mesh? side(Mesh? m, Func<string, bool> byBone, Func<Vector3, bool> byPos) => m == null ? null : m.FilterBones(byBone) ?? m.Filter(byPos);
            return z switch
            {
                "head" => posed(helmet ?? head),
                "torso" => Both(posed(torso), posed(bodyPart("m_body_Torso.skinm"))),
                "leftArm" => Both(posed(side(arms, n => Arm(n, "Left"), c => c.X < -.05f && c.Z > 1.0f)), posed(bodyPart("m_body_armL.skinm"))),
                "rightArm" => Both(posed(side(arms, n => Arm(n, "Right"), c => c.X > .05f && c.Z > 1.0f)), posed(bodyPart("m_body_armR.skinm"))),
                "leftLeg" => Both(posed(side(legs, n => Leg(n, "Left"), c => c.X < 0 && c.Z < 1.1f)), posed(bodyPart("m_body_legL.skinm"))),
                "rightLeg" => Both(posed(side(legs, n => Leg(n, "Right"), c => c.X > 0 && c.Z < 1.1f)), posed(bodyPart("m_body_legR.skinm"))),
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
