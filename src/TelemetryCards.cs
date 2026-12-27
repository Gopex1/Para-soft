using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ParallaxSignature;

/// <summary>Valeur d'une carte : texte affiché, remplissage de la jauge (0..1) et couleur éventuellement changée.</summary>
public sealed record CardValue(string Text, float? Ratio = null, string? Color = null);

/// <summary>Définition d'une carte de télémétrie (même liste pour la page et pour l'affichage en jeu).</summary>
public sealed record CardDef(string Id, string Cat, string Section, string Label, string Icon, string Color, Func<TelemetryFrame, CardValue?> Get);

public static partial class TelemetryCards
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public static readonly string[] DefaultSelection = { "sante", "oxygene", "faim", "soif", "coque", "boucliers", "carb_q" };

    // Couleurs (mêmes valeurs côté page)
    public static readonly Dictionary<string, string> Colors = new()
    {
        ["g"] = "#4ADE80", ["o"] = "#F5A524", ["b"] = "#38BDF8", ["r"] = "#F87171", ["p"] = "#A78BFA", ["w"] = "#C9CED6", ["red"] = "#E50914"
    };

    // Icônes 24×24 tracées en traits (commandes M L H V C A Z seulement)
    public static readonly Dictionary<string, string> Icons = new()
    {
        ["heart"] = "M12 20C12 20 4 15 4 9.5A4 4 0 0 1 12 7A4 4 0 0 1 20 9.5C20 15 12 20 12 20Z",
        ["o2"] = "M4 9h11a3 3 0 1 0 -3 -3M4 13h14a3 3 0 1 1 -3 3M4 17h6",
        ["food"] = "M7 3v8M5 3v5a2 2 0 0 0 4 0V3M7 11v10M16 3C14 5 14 9 16 11v10",
        ["drop"] = "M12 3C12 3 18 9.5 18 14A6 6 0 0 1 6 14C6 9.5 12 3 12 3Z",
        ["temp"] = "M10 14V5a2 2 0 0 1 4 0v9a4 4 0 1 1 -4 0Z",
        ["pulse"] = "M3 12h4l2 -5l4 10l2 -5h6",
        ["drunk"] = "M8 3h8l-1 7a3 3 0 0 1 -6 0ZM12 13v7M8 21h8",
        ["grav"] = "M12 4v16M5 11l7 -7l7 7",
        ["press"] = "M12 3A9 9 0 1 0 21 12M12 12l5 -5",
        ["seat"] = "M7 4v9h10M7 13l-1 7M17 13v7",
        ["role"] = "M9 8a3 3 0 1 0 6 0a3 3 0 1 0 -6 0M5 20C6 16 9 14 12 14C15 14 18 16 19 20",
        ["pin"] = "M12 21C12 21 6 15 6 10A6 6 0 0 1 18 10C18 15 12 21 12 21ZM12 10h.01",
        ["planet"] = "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3ZM3 12h18",
        ["law"] = "M12 3l8 4v5C20 17 16 20 12 21C8 20 4 17 4 12V7Z",
        ["team"] = "M9 8a3 3 0 1 0 6 0a3 3 0 1 0 -6 0M3 20C4 16 8 14 12 14S20 16 21 20M3.5 11a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M16.5 11a2 2 0 1 0 4 0a2 2 0 1 0 -4 0",
        ["wallet"] = "M4 7h14a2 2 0 0 1 2 2v9a2 2 0 0 1 -2 2H4ZM4 7l11 -3v3M16 13h2",
        ["ship"] = "M12 3l3 7l6 3l-6 2l-3 6l-3 -6l-6 -2l6 -3Z",
        ["shield"] = "M12 3l8 3v6C20 17 16 20 12 21C8 20 4 17 4 12V6Z",
        ["hull"] = "M4 15l8 -11l8 11l-8 5Z",
        ["speed"] = "M4 16A8 8 0 1 1 20 16M12 16l4 -5",
        ["alt"] = "M3 20l6 -9l4 5l3 -4l5 8Z",
        ["head"] = "M12 3l4 9l-4 -2l-4 2Z",
        ["fuel"] = "M6 21V5a2 2 0 0 1 2 -2h6a2 2 0 0 1 2 2v16M4 21h14M16 9l3 3v6",
        ["qt"] = "M4 12h10M10 6l6 6l-6 6M18 5v14",
        ["gear"] = "M6 14h12M8 14l-2 6M16 14l2 6M12 4v10",
        ["light"] = "M9 18h6M10 21h4M12 3A6 6 0 0 0 9 14v2h6v-2A6 6 0 0 0 12 3Z",
        ["mode"] = "M12 3A9 9 0 1 0 12 21A9 9 0 1 0 12 3ZM12 8A4 4 0 1 0 12 16A4 4 0 1 0 12 8Z",
        ["gun"] = "M3 10h14l3 2l-3 2H3ZM7 14v4",
        ["decoy"] = "M12 3v6M12 15v6M3 12h6M15 12h6",
        ["power"] = "M12 3v8M7 6A7 7 0 1 0 17 6",
        ["door"] = "M6 21V4h12v17M4 21h16M14 12h.01",
        ["rad"] = "M10 12a2 2 0 1 0 4 0a2 2 0 1 0 -4 0M12 3v5M4.5 17l4 -2.5M19.5 17l-4 -2.5",
        ["net"] = "M5 12A10 10 0 0 1 19 12M8 15A6 6 0 0 1 16 15M12 18h.01",
        ["fps"] = "M3 5h18v12H3ZM8 21h8M12 17v4",
        ["alert"] = "M12 4l9 16H3ZM12 10v4M12 17h.01",
        ["assist"] = "M12 5v14M5 12h14",
        ["cool"] = "M12 3v18M4.2 7.5l15.6 9M4.2 16.5l15.6 -9",
        ["radar"] = "M12 12L19 5M12 3A9 9 0 1 0 21 12",
        ["target"] = "M12 3v4M12 17v4M3 12h4M17 12h4M9 12a3 3 0 1 0 6 0a3 3 0 1 0 -6 0"
    };

    public static readonly (string Id, string Label)[] Categories =
    {
        ("perso", "Personnage"), ("vaisseau", "Vaisseau"), ("systemes", "Systèmes"), ("armes", "Armes"), ("corpo", "Corpo")
    };

    /* ------------------------------------------------------------ formats */
    private static string N(double v, int d = 0) => v.ToString(d == 0 ? "N0" : "N" + d, Fr);
    private static string Pct(float v) => $"{N(Math.Round(Math.Clamp(v, 0, 1) * 100))} %";
    private static float R(float v) => Math.Clamp(v, 0, 1);
    private static CardValue? Ship(TelemetryFrame f, Func<CardValue?> get) => f.HasVehicle ? get() : null;

    private static CardValue? Gauge(float? cur, float? max, string? unit = null, float low = 0)
    {
        if (cur is not float c || max is not float m || m <= 0) return null;
        var r = c / m;
        return new CardValue(unit == "%" ? Pct(r) : $"{N(c, c % 1 == 0 ? 0 : 1)} / {N(m)}", R(r), low > 0 && r < low ? "r" : null);
    }

    private static string Deploy(int? s) => s switch { 1 => "Rentré", 2 => "Sortie…", 3 => "Sorti", 4 => "Rentrée…", _ => "—" };

    private static CardValue? Assist(TelemetryFrame f, string key) =>
        !f.HasVehicle || !f.Assists.TryGetValue(key, out var v) ? null
        : v switch { 2 => new CardValue("Actif", 1, "g"), 1 => new CardValue("Inactif", 0, "w"), _ => new CardValue("Indisponible", 0, "w") };

    private static CardValue? Power(TelemetryFrame f, string key) =>
        !f.HasVehicle || !f.Power.TryGetValue(key, out var v) ? null : v ? new CardValue("Allumé", 1, "g") : new CardValue("Éteint", 0, "r");

    private static CardValue? Light(TelemetryFrame f, string key) =>
        !f.HasVehicle || !f.Annunciators.TryGetValue(key, out var v) ? null : v switch
        {
            1 => new CardValue("Normal", 1, "g"),
            2 => new CardValue("Éteint", 0, "w"),
            3 or 4 => new CardValue("Alerte", 0.5f, "o"),
            5 or 6 => new CardValue("Alerte majeure", 1, "r"),
            _ => null
        };

    private static readonly Dictionary<int, string> OperatorModes = new()
    {
        [1] = "Inactif", [2] = "Vol", [3] = "Combat", [4] = "Tourelle", [5] = "Missiles", [6] = "Scan", [7] = "Minage",
        [8] = "Navigation quantique", [9] = "Ravitaillement", [11] = "Salvage"
    };

    private static readonly Dictionary<string, string> Makers = new()
    {
        ["KLWE"] = "Klaus & Werner", ["BEHR"] = "Behring", ["GATS"] = "Gallenson", ["ESPR"] = "Esperia", ["AMRS"] = "Amon & Reese",
        ["APAR"] = "Apocalypse Arms", ["HRST"] = "Hurston", ["MXOX"] = "MaxOx", ["JOKR"] = "Joker", ["KRIG"] = "Kruger", ["PRAR"] = "Preacher"
    };

    [GeneratedRegex(@"_\d{6,}$")]
    private static partial Regex IdSuffix();
    [GeneratedRegex("([a-z])([A-Z])")]
    private static partial Regex Camel();

    public static string WeaponName(string raw)
    {
        var parts = IdSuffix().Replace(raw ?? "", "").Split('_');
        var maker = parts.Length > 1 && Makers.TryGetValue(parts[0], out var m) ? m : null;
        var rest = Camel().Replace(string.Join(' ', parts.Skip(maker != null ? 1 : 0)), "$1 $2");
        return maker != null ? $"{rest} ({maker})" : rest;
    }

    /* ------------------------------------------------------------ cartes */
    public static readonly CardDef[] All = Build();

    /// <summary>Valeur de la carte « Corpo en direct » (nombre de membres en jeu), tenue à jour par le programme.</summary>
    public static CardValue? CorpoValue;
    public static CardValue? OperationValue;   // carte « Raid en cours »

    private static CardDef[] Build()
    {
        var l = new List<CardDef>();
        void C(string id, string cat, string sec, string label, string icon, string color, Func<TelemetryFrame, CardValue?> get) =>
            l.Add(new CardDef(id, cat, sec, label, icon, color, get));

        // Personnage
        C("sante", "perso", "Constantes", "Santé", "heart", "g", f => Gauge(f.HealthCur, f.HealthMax, null, .3f));
        C("oxygene", "perso", "Constantes", "Oxygène", "o2", "g", f => Gauge(f.OxygenCur, f.OxygenMax, "%", .25f));
        C("faim", "perso", "Constantes", "Faim", "food", "o", f => Gauge(f.HungerCur, f.HungerMax, null, .15f));
        C("soif", "perso", "Constantes", "Soif", "drop", "b", f => Gauge(f.ThirstCur, f.ThirstMax, null, .15f));
        C("temperature", "perso", "Constantes", "Température", "temp", "o",
            f => f.BodyTemp is float t && t > 0 ? new CardValue($"{N(t, 1)} °C", R((t - 30) / 14), t > 39 || t < 35 ? "r" : null) : null);
        C("coeur", "perso", "Constantes", "Cœur", "pulse", "r", f => f.HeartRate > 0 ? new CardValue($"{N(f.HeartRate)} bpm", R(f.HeartRate / 200)) : null);
        C("ivresse", "perso", "Constantes", "Ivresse", "drunk", "p", f => new CardValue(N(f.Intoxication), R(f.Intoxication / 100f)));

        C("posture", "perso", "État", "Posture", "seat", "b",
            f => f.Locomotion switch { 1 => new("À pied", 1), 2 => new("En EVA", 1), 3 => new("Assis", 1), _ => null });
        C("role", "perso", "État", "Rôle", "role", "b",
            f => f.CrewRole switch { 1 => new("Pilote", 1), 2 => new("Tireur", 1), 3 => new("Équipage", 1), _ => null });
        C("siege", "perso", "État", "Siège", "seat", "w", f => SeatLabel(f.SeatName) is string st ? new CardValue(st) : null);
        C("poste", "perso", "État", "Poste", "mode", "o",
            f => f.OperatorMode is int op && OperatorModes.TryGetValue(op, out var m) ? new CardValue(m, 1) : null);
        C("crimestat", "perso", "État", "CrimeStat", "law", "g",
            f => new CardValue(N(f.CrimeStat), R(f.CrimeStat / 5f), f.CrimeStat > 0 ? "r" : null));
        // Vignettes des membres de la corpo en jeu (dessinées à part : pseudo, vaisseau ou à pied, zone, bonhomme, points de vie)
        C("corpo", "corpo", "Corpo en direct", "Corpo en direct", "team", "g", _ => CorpoValue);
        // Raid en cours : chrono, ordre et équipages des participants (dessinée à part)
        C("operation", "corpo", "Corpo en direct", "Raid en cours", "team", "b", _ => OperationValue);
        C("solde", "perso", "État", "Solde", "wallet", "g", f => f.Balance is long b ? new CardValue($"{N(b)} aUEC", 1) : null);

        C("lieu", "perso", "Lieu", "Lieu", "pin", "w", f => f.Place is string p ? new CardValue(p) : null);
        C("position", "perso", "Lieu", "Position", "planet", "w", f => f.FullPlace is string p ? new CardValue(p) : null);
        C("systeme", "perso", "Lieu", "Système", "planet", "w", f => f.StarSystem is string s ? new CardValue(s) : null);
        C("juridiction", "perso", "Lieu", "Juridiction", "law", "w", f => string.IsNullOrWhiteSpace(f.Jurisdiction) ? null : new CardValue(f.Jurisdiction!));
        C("armistice", "perso", "Lieu", "Zone d’armistice", "shield", "g", f => new CardValue(f.Armistice ? "Oui" : "Non", f.Armistice ? 1 : 0));
        C("contrat", "perso", "Lieu", "Contrat suivi", "target", "o", f => string.IsNullOrWhiteSpace(f.ContractTitle) ? null : new CardValue(f.ContractTitle!));

        C("gravite", "perso", "Environnement", "Gravité", "grav", "b", f => new CardValue($"{N(f.Gravity, 2)} G", R(f.Gravity / 2)));
        C("pression", "perso", "Environnement", "Pression", "press", "b", f => new CardValue(N(f.Pressure, 2), R(f.Pressure / 2)));
        C("air", "perso", "Environnement", "Air", "o2", "g", f => f.Breathable ? new CardValue("Respirable", 1) : new CardValue("Non respirable", 1, "r"));
        C("exterieur", "perso", "Environnement", "Extérieur", "temp", "o", f => new CardValue($"{N(f.ExternalTemp)} °C", R((f.ExternalTemp + 50) / 150)));
        C("radiation", "perso", "Environnement", "Radiation", "rad", "p", f => new CardValue(N(f.Radiation, 2), R(f.Radiation / 10), f.Radiation > 1 ? "r" : null));

        // Vaisseau
        C("nom", "vaisseau", "Vaisseau", "Nom", "ship", "w", f => Ship(f, () => new CardValue(string.IsNullOrWhiteSpace(f.ShipName) ? f.ShipKey ?? "—" : f.ShipName)));
        C("constructeur", "vaisseau", "Vaisseau", "Constructeur", "ship", "w", f => Ship(f, () => string.IsNullOrWhiteSpace(f.Manufacturer) ? null : new CardValue(f.Manufacturer)));
        C("type", "vaisseau", "Vaisseau", "Type", "ship", "w",
            f => Ship(f, () => new CardValue(f.VehicleType switch { 1 => "Vaisseau", 2 => "Véhicule terrestre", 3 => "Gravlev", 4 => "Bateau", _ => "—" })));
        C("coque", "vaisseau", "Vaisseau", "Coque", "hull", "g",
            f => Ship(f, () => f.Hull is float h ? new CardValue(Pct(h), R(h), h < .25f ? "r" : h < .5f ? "o" : null) : null));
        C("boucliers", "vaisseau", "Vaisseau", "Boucliers", "shield", "b", f => Ship(f, () => f.ShieldLevel is float s ? new CardValue(Pct(s), R(s)) : null));
        C("mode", "vaisseau", "Vaisseau", "Mode", "mode", "r",
            f => Ship(f, () => f.MasterMode switch { 1 => new("Navigation", 1, "b"), 2 => new("SCM (combat)", 1), 3 => new("Discrétion", 1, "p"), _ => null }));
        C("portes", "vaisseau", "Vaisseau", "Portes", "door", "w",
            f => Ship(f, () => f.DoorOpen is null && f.DoorLock is null ? null
                : new CardValue($"{(f.DoorOpen == 1 ? "Ouvertes" : "Fermées")}{(f.DoorLock == 2 ? ", verrouillées" : f.DoorLock == 1 ? ", déverrouillées" : "")}")));
        C("lumieres", "vaisseau", "Vaisseau", "Lumières", "light", "o", f => Ship(f, () => new CardValue(f.Lights ? "Allumées" : "Éteintes", f.Lights ? 1 : 0)));

        C("pose", "vaisseau", "Vol", "Posé", "gear", "w", f => Ship(f, () => new CardValue(f.Landed ? "Oui" : "Non")));
        C("train", "vaisseau", "Vol", "Train", "gear", "w", f => Ship(f, () => f.Gear is int g ? new CardValue(Deploy(g)) : null));
        C("vtol", "vaisseau", "Vol", "VTOL", "gear", "w", f => Ship(f, () => f.Vtol is int g ? new CardValue(Deploy(g)) : null));
        C("transformation", "vaisseau", "Vol", "Transformation", "gear", "w", f => Ship(f, () => f.Transformation is int g ? new CardValue(Deploy(g)) : null));
        C("vitesse", "vaisseau", "Vol", "Vitesse", "speed", "b", f => Ship(f, () => new CardValue($"{N(f.Speed)} m/s", R(f.Speed / 1200))));
        // Loin d'une planète (pas d'altitude), le jeu ne donne pas de vitesse verticale : un trait plutôt que « 0,0 m/s »
        C("vvert", "vaisseau", "Vol", "Vitesse verticale", "alt", "b", f => Ship(f, () => f.Altitude == null && f.VerticalSpeed == 0
            ? new CardValue("—") : new CardValue($"{(f.VerticalSpeed > 0 ? "+" : "")}{N(f.VerticalSpeed, 1)} m/s")));
        C("altradar", "vaisseau", "Vol", "Altitude radar", "alt", "b", f => Ship(f, () => f.RadarAltitude > 0 ? new CardValue($"{N(f.RadarAltitude)} m") : null));
        C("altitude", "vaisseau", "Vol", "Altitude", "alt", "b", f => Ship(f, () => f.Altitude is float a ? new CardValue($"{N(a)} m") : null));
        C("cap", "vaisseau", "Vol", "Cap", "head", "w", f => Ship(f, () => new CardValue($"{N(f.Heading)}°")));
        C("gforce", "vaisseau", "Vol", "Accélération", "grav", "o",
            f => Ship(f, () => f.GCurrent is float g ? new CardValue($"{N(g, 1)} G", R(Math.Abs(g) / 10), Math.Abs(g) > 6 ? "r" : null) : null));
        C("densite", "vaisseau", "Vol", "Densité de l’air", "press", "b", f => Ship(f, () => new CardValue(N(f.AirDensity, 2), R(f.AirDensity))));

        C("hydrogene", "vaisseau", "Carburant et boost", "Hydrogène", "fuel", "g", f => Ship(f, () =>
            f.Power.TryGetValue("moteurs", out var on) && !on ? new CardValue("Moteurs éteints", 0, "w")
            : new CardValue(Pct(f.Hydrogen), R(f.Hydrogen), f.Hydrogen < .15f ? "o" : null)));
        C("carb_q", "vaisseau", "Carburant et boost", "Carburant Q.", "qt", "o", f => Ship(f, () =>
            f.QuantumFuel is not float q ? null
            : f.QtState == 1 ? new CardValue("Moteur Q. coupé", 0, "w")
            : new CardValue(Pct(q), R(q), q < .1f ? "r" : null)));
        C("boost", "vaisseau", "Carburant et boost", "Boost", "speed", "g",
            f => Ship(f, () => f.BoostReserve >= 0 ? new CardValue(Pct(f.BoostReserve) + (f.BoostEngaged ? " · actif" : ""), R(f.BoostReserve)) : null));
        C("saut", "vaisseau", "Carburant et boost", "Saut quantique", "qt", "g", f => Ship(f, () => f.QtState switch
        {
            1 => new("Moteur coupé", 0, "w"),
            2 => new("Prêt", 1),
            3 => new($"Alignement {Pct(f.QtSpool)}", R(f.QtSpool), "o"),
            4 => new(f.QtEta is float eta ? $"En saut · {N(eta)} s" : "En saut", 1, "b"),
            5 => new("Refroidissement", .5f, "o"),
            _ => null
        }));
        C("destination", "vaisseau", "Carburant et boost", "Destination", "pin", "b",
            f => Ship(f, () => f.QtState == 4 && !string.IsNullOrWhiteSpace(f.QtDestination) ? new CardValue(f.QtDestination!) : null));

        // Systèmes
        foreach (var (k, label) in new[] { ("centrales", "Centrales"), ("moteurs", "Moteurs"), ("armes", "Armes"), ("refroidisseurs", "Refroidisseurs"),
                     ("survie", "Survie"), ("gravite", "Gravité artificielle"), ("capteurs", "Capteurs"), ("generateurs_boucliers", "Générateurs boucliers"),
                     ("emetteurs_boucliers", "Émetteurs boucliers") })
            C("pw_" + k, "systemes", "Alimentation", label, "power", "g", f => Power(f, k));
        foreach (var (k, label) in new[] { ("couple", "Couplé"), ("compensation_gravite", "Compensation gravité"), ("limiteur_g", "Limiteur G"),
                     ("croisiere", "Croisière"), ("limiteur_vitesse", "Limiteur de vitesse"), ("assistance_proximite", "Assistance proximité"),
                     ("assistance_atterrissage", "Assistance atterrissage") })
            C("as_" + k, "systemes", "Assistances de vol", label, "assist", "b", f => Assist(f, k));
        foreach (var (k, label, icon) in new[] { ("pwr", "Alimentation", "power"), ("wpn", "Armes", "gun"), ("thr", "Propulseurs", "speed"),
                     ("shld", "Boucliers", "shield"), ("cool", "Refroidissement", "cool"), ("qdrv", "Quantique", "qt"), ("radr", "Radar", "radar"),
                     ("prox", "Proximité", "alert"), ("hit", "Impacts", "alert"), ("misl", "Missiles", "alert") })
            C("vo_" + k, "systemes", "Voyants", label, icon, "g", f => Light(f, k));
        C("fps", "systemes", "Jeu", "Images/s", "fps", "g", f => f.Fps is float v ? new CardValue(N(v), R(v / 120), v < 25 ? "o" : null) : null);
        C("ping", "systemes", "Jeu", "Ping", "net", "b", f => f.PingMs is float v ? new CardValue($"{N(v)} ms", R(v / 300), v > 150 ? "o" : null) : null);
        C("perte", "systemes", "Jeu", "Perte de paquets", "net", "o", f => f.PacketLoss is float v ? new CardValue($"{N(v, 1)} %", R(v / 10), v > 2 ? "r" : null) : null);
        C("serveur", "systemes", "Jeu", "Serveur (i/s)", "fps", "p", f => f.ServerFps is float v ? new CardValue(N(v), R(v / 30), v < 10 ? "r" : null) : null);
        C("shard", "systemes", "Jeu", "Serveur", "planet", "w", f => string.IsNullOrWhiteSpace(f.Shard) ? null : new CardValue(f.Shard!));
        // Serveur et ping sur une seule carte (la couleur suit le ping)
        C("serveur_ping", "systemes", "Jeu", "Serveur et ping", "net", "b", f =>
            string.IsNullOrWhiteSpace(f.Shard) && f.PingMs is null ? null
            : new CardValue($"{(string.IsNullOrWhiteSpace(f.Shard) ? "—" : f.Shard)}{(f.PingMs is float p ? $" · {N(p)} ms" : "")}",
                f.PingMs is float q ? R(1 - q / 300) : null, f.PingMs is float c ? (c > 150 ? "r" : c > 80 ? "o" : "g") : null));

        // Armes
        C("preset", "armes", "Armement", "Groupe d’armes", "gun", "r", f => Ship(f, () => string.IsNullOrWhiteSpace(f.WeaponPreset) ? null : new CardValue(f.WeaponPreset!)));
        C("cardans", "armes", "Armement", "Cardans", "target", "o", f => Ship(f, () => f.Weapons.Count == 0 ? null : new CardValue(f.GimbalsLocked ? "Verrouillés" : "Libres", f.GimbalsLocked ? 1 : 0)));
        C("armes_on", "armes", "Armement", "Armes alimentées", "gun", "g",
            f => Ship(f, () => f.Weapons.Count == 0 ? null : new CardValue($"{f.Weapons.Count(w => w.Powered)} / {f.Weapons.Count}", (float)f.Weapons.Count(w => w.Powered) / f.Weapons.Count)));
        C("leurres", "armes", "Contre-mesures", "Leurres", "decoy", "o", f => Ship(f, () => f.Decoys is uint d ? new CardValue(N(d), R(d / 48f)) : null));
        C("brouilleurs", "armes", "Contre-mesures", "Brouilleurs", "decoy", "p", f => Ship(f, () => f.Noise is uint n ? new CardValue(N(n), R(n / 10f)) : null));
        return l.ToArray();
    }

    /// <summary>Cartes « armes » : une par type d'arme montée (ajoutées à la volée).</summary>
    public static IEnumerable<(CardDef Def, CardValue Value)> WeaponCards(TelemetryFrame f)
    {
        if (!f.HasVehicle) yield break;
        foreach (var g in f.Weapons.GroupBy(w => WeaponName(w.Name)))
        {
            var count = g.Count();
            var on = g.Count(w => w.Powered);
            var def = new CardDef("arme:" + g.Key, "armes", "Armes montées", g.Key, "gun", "r", _ => null);
            yield return (def, new CardValue($"×{count} · {(on == count ? "alimentées" : on == 0 ? "éteintes" : $"{on} alimentée(s)")}", (float)on / count, on > 0 ? "g" : "w"));
        }
    }

    /// <summary>Toutes les cartes avec leur valeur actuelle (null = pas de donnée).</summary>
    public static List<(CardDef Def, CardValue? Value)> Evaluate(TelemetryFrame? f)
    {
        var list = new List<(CardDef, CardValue?)>();
        foreach (var d in All)
        {
            CardValue? v = null;
            if (f != null) { try { v = d.Get(f); } catch { v = null; } }
            list.Add((d, v));
        }
        if (f != null) foreach (var (d, v) in WeaponCards(f)) list.Add((d, v));
        return list;
    }

    /* --------------------------------------------- tracé des icônes (GDI+) */
    private static readonly Dictionary<string, GraphicsPath> PathCache = new();

    /// <summary>Convertit un tracé SVG simple (M L H V C A Z, absolus ou relatifs) en GraphicsPath 24×24.</summary>
    public static GraphicsPath IconPath(string key)
    {
        if (PathCache.TryGetValue(key, out var cached)) return cached;
        var gp = new GraphicsPath();
        if (Icons.TryGetValue(key, out var d))
        {
            try { ParsePath(d, gp); } catch { /* icône ignorée */ }
        }
        PathCache[key] = gp;
        return gp;
    }

    [GeneratedRegex(@"[MmLlHhVvCcAaZz]|-?(?:\d+\.?\d*|\.\d+)(?:e-?\d+)?")]
    private static partial Regex Tokens();

    private static void ParsePath(string d, GraphicsPath gp)
    {
        var tokens = Tokens().Matches(d).Select(m => m.Value).ToList();
        var i = 0;
        char cmd = 'M';
        float x = 0, y = 0, sx = 0, sy = 0;
        float Num() => float.Parse(tokens[i++], CultureInfo.InvariantCulture);
        bool IsNum() => i < tokens.Count && !char.IsLetter(tokens[i][0]);
        while (i < tokens.Count)
        {
            if (!IsNum()) cmd = tokens[i++][0];
            var rel = char.IsLower(cmd);
            switch (char.ToUpperInvariant(cmd))
            {
                case 'M':
                    {
                        var nx = Num(); var ny = Num();
                        if (rel) { nx += x; ny += y; }
                        gp.StartFigure();
                        x = sx = nx; y = sy = ny;
                        cmd = rel ? 'l' : 'L';   // coordonnées suivantes = lignes
                        break;
                    }
                case 'L':
                    {
                        var nx = Num(); var ny = Num();
                        if (rel) { nx += x; ny += y; }
                        gp.AddLine(x, y, nx, ny); x = nx; y = ny;
                        break;
                    }
                case 'H': { var nx = Num(); if (rel) nx += x; gp.AddLine(x, y, nx, y); x = nx; break; }
                case 'V': { var ny = Num(); if (rel) ny += y; gp.AddLine(x, y, x, ny); y = ny; break; }
                case 'C':
                    {
                        var x1 = Num(); var y1 = Num(); var x2 = Num(); var y2 = Num(); var nx = Num(); var ny = Num();
                        if (rel) { x1 += x; y1 += y; x2 += x; y2 += y; nx += x; ny += y; }
                        gp.AddBezier(x, y, x1, y1, x2, y2, nx, ny); x = nx; y = ny;
                        break;
                    }
                case 'A':
                    {
                        var rx = Num(); var ry = Num(); Num(); var large = Num() != 0; var sweep = Num() != 0; var nx = Num(); var ny = Num();
                        if (rel) { nx += x; ny += y; }
                        AddArc(gp, x, y, rx, ry, large, sweep, nx, ny); x = nx; y = ny;
                        break;
                    }
                case 'Z':
                    gp.CloseFigure(); x = sx; y = sy;
                    break;
                default:
                    i++;
                    break;
            }
        }
    }

    /// <summary>Arc SVG (rayon unique, sans rotation) converti en arc GDI+.</summary>
    private static void AddArc(GraphicsPath gp, float x1, float y1, float rx, float ry, bool large, bool sweep, float x2, float y2)
    {
        var r = Math.Max(rx, ry);
        if (r <= 0 || (x1 == x2 && y1 == y2)) { gp.AddLine(x1, y1, x2, y2); return; }
        double dx = (x2 - x1) / 2.0, dy = (y2 - y1) / 2.0;
        var d2 = dx * dx + dy * dy;
        if (d2 > r * r) r = (float)Math.Sqrt(d2);   // rayon trop petit : on l'agrandit, comme le fait SVG
        var h = Math.Sqrt(Math.Max(0, r * r - d2));
        var len = Math.Sqrt(d2);
        double mx = (x1 + x2) / 2.0, my = (y1 + y2) / 2.0;
        var sign = large == sweep ? -1 : 1;
        var cx = mx + sign * h * (-dy) / len;
        var cy = my + sign * h * dx / len;
        var a1 = Math.Atan2(y1 - cy, x1 - cx) * 180 / Math.PI;
        var a2 = Math.Atan2(y2 - cy, x2 - cx) * 180 / Math.PI;
        var sweepDeg = a2 - a1;
        if (sweep && sweepDeg < 0) sweepDeg += 360;
        if (!sweep && sweepDeg > 0) sweepDeg -= 360;
        gp.AddArc((float)(cx - r), (float)(cy - r), 2 * r, 2 * r, (float)a1, (float)sweepDeg);
    }

    // Nom technique du siège (ex. « ARGO_MOLE_SCItem_Seat_1017084156755 ») → libellé lisible, ou rien
    static string? SeatLabel(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var s = raw.ToLowerInvariant();
        if (!s.Contains('_') && !System.Text.RegularExpressions.Regex.IsMatch(s, @"\d{5,}")) return raw.Trim();
        (string k, string l)[] map = {
            ("copilot", "Copilote"), ("co_pilot", "Copilote"), ("pilot", "Pilote"), ("turret", "Tourelle"), ("gunner", "Artilleur"),
            ("mining", "Minage"), ("salvage", "Récupération"), ("tractor", "Rayon tracteur"), ("engineer", "Ingénierie"),
            ("bed", "Lit"), ("medical", "Médical"), ("passenger", "Passager"), ("operator", "Opérateur"), ("remote", "Tourelle"),
        };
        foreach (var (k, l) in map) if (s.Contains(k)) return l;
        return null;
    }
}
