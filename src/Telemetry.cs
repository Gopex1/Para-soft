using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace ParallaxSignature;

/* ==========================================================================
   Télémétrie officielle de Star Citizen.
   Le jeu, quand on l'active dans son fichier user.cfg, sert lui-même l'état du
   joueur et du vaisseau aux programmes du PC, uniquement en local (127.0.0.1).
   Rien n'est lu dans la mémoire ni dans le réseau du jeu.
   ========================================================================== */

public sealed class TelemetryLocation
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>Une image de la télémétrie, déjà décodée (champs utiles seulement).</summary>
public sealed class TelemetryFrame
{
    public DateTime At { get; set; } = DateTime.UtcNow;
    public ulong Sequence { get; set; }

    // Jeu
    public int GameState { get; set; }            // 1 menu, 2 chargement, 3 en jeu
    public bool MenuOpen { get; set; }
    public string? GameMode { get; set; }
    // Infos de débogage (seulement si server.game.telemetry.debug.displayinfo = 1)
    public float? Fps { get; set; }
    public float? PingMs { get; set; }
    public float? PacketLoss { get; set; }
    public float? ServerFps { get; set; }
    public string? Shard { get; set; }

    // Vaisseau
    public bool HasVehicle => !string.IsNullOrEmpty(ShipClass) || !string.IsNullOrEmpty(ShipName);
    public string ShipName { get; set; } = "";
    public string ShipClass { get; set; } = "";
    public string Manufacturer { get; set; } = "";
    public int VehicleType { get; set; }
    public bool Landed { get; set; }
    public bool Lights { get; set; }
    public int? DoorOpen { get; set; }            // 1 ouvertes, 2 fermées
    public int? DoorLock { get; set; }            // 1 déverrouillées, 2 verrouillées
    public int? Vtol { get; set; }
    public int? Transformation { get; set; }
    public float? Altitude { get; set; }
    public float AirDensity { get; set; }
    public bool BoostEngaged { get; set; }
    public Dictionary<string, int> Annunciators { get; } = new();   // 1 normal, 2 éteint, 3-4 mineur, 5-6 majeur
    public int? Gear { get; set; }                // 1 rentré, 2 sortie en cours, 3 sorti, 4 rentrée en cours
    public float Speed { get; set; }
    public float Hydrogen { get; set; }           // 0..1
    public float? QuantumFuel { get; set; }       // 0..1
    public float? GCurrent { get; set; }
    public float? GMax { get; set; }
    public float BoostReserve { get; set; } = -1;
    public float RadarAltitude { get; set; }
    public float VerticalSpeed { get; set; }
    public float Heading { get; set; }
    public float? ShieldLevel { get; set; }       // 0..1
    public List<float> ShieldFaces { get; } = new();
    public float? Hull { get; set; }              // 0..1
    public int MasterMode { get; set; }           // 1 navigation, 2 combat, 3 discrétion
    public bool Spooled { get; set; }
    public Dictionary<string, bool> Power { get; } = new();
    public Dictionary<string, int> Assists { get; } = new();   // 0 indisponible, 1 disponible, 2 actif
    public int QtState { get; set; }              // 1 arrêt, 2 prêt, 3 alignement, 4 en saut, 5 refroidissement
    public float QtSpool { get; set; }
    public string? QtDestination { get; set; }
    public float? QtEta { get; set; }
    public double? QtRemaining { get; set; }

    // Armes
    public List<(string Name, bool Powered)> Weapons { get; } = new();
    public string? WeaponPreset { get; set; }
    public bool GimbalsLocked { get; set; }
    public uint? Decoys { get; set; }
    public uint? Noise { get; set; }

    // Joueur
    public float? HealthCur { get; set; }
    public float? HealthMax { get; set; }
    public float? OxygenCur { get; set; }
    public float? OxygenMax { get; set; }
    public float? HungerCur { get; set; }
    public float? HungerMax { get; set; }
    public float? ThirstCur { get; set; }
    public float? ThirstMax { get; set; }
    public float? BodyTemp { get; set; }
    public float HeartRate { get; set; }
    public float Gravity { get; set; }
    public float Pressure { get; set; }
    public int Intoxication { get; set; }
    public string? SeatName { get; set; }
    public long? Balance { get; set; }            // affiché seulement sur ce PC, jamais envoyé
    public uint CrimeStat { get; set; }
    public int Locomotion { get; set; }           // 1 à pied, 2 EVA, 3 assis
    public int CrewRole { get; set; }             // 1 pilote, 2 tireur, 3 équipage
    public int? OperatorMode { get; set; }
    public List<TelemetryLocation> Location { get; } = new();
    public string? Jurisdiction { get; set; }
    public bool Armistice { get; set; }
    public string PlayerName { get; set; } = "";
    public float ExternalTemp { get; set; }
    public float Radiation { get; set; }
    public bool Breathable { get; set; }
    public string? ContractTitle { get; set; }
    public string? ContractObjective { get; set; }

    /// <summary>Nom du vaisseau au format des zones enregistrées (« DRAK Golem »).</summary>
    public string? ShipKey => string.IsNullOrWhiteSpace(ShipClass) ? null : ShipClass.Replace('_', ' ').Trim();

    /// <summary>Lieu le plus précis (« People's Service Station Alpha »).</summary>
    public string? Place => Location.Count > 0 ? Pretty(Location[^1]) : null;
    /// <summary>Planète (avec ses lunes) où se trouve le joueur, pour le radar de la corpo (« microTech »).</summary>
    public string? Body => Location.Count > 2 ? Pretty(Location[1]) : null;
    /// <summary>Système (« Nyx »).</summary>
    public string? StarSystem => Location.Count > 0 ? Pretty(Location[0]).Replace(" System", "").Replace("Système ", "") : null;

    /// <summary>Chemin du lieu : « Stanton › Crusader › Yela ».</summary>
    public string? FullPlace
    {
        get
        {
            var names = Location.Select(Pretty).Where(n => !string.IsNullOrWhiteSpace(n))
                .Select((n, i) => i == 0 ? n.Replace(" System", "").Replace("Système ", "") : n).ToList();
            var clean = names.Where((n, i) => i == 0 || !string.Equals(n, names[i - 1], StringComparison.OrdinalIgnoreCase)).ToList();
            // Système › planète › lune (ou lieu) : trois niveaux au plus, pour rester lisible sur une carte
            return clean.Count == 0 ? null : string.Join(" › ", clean.Take(3));
        }
    }

    private static string Pretty(TelemetryLocation l) => string.IsNullOrWhiteSpace(l.Name) ? l.Id : l.Name;
}

/// <summary>Lecture minimale du format protobuf (seul ce dont on a besoin).</summary>
internal sealed class Pb
{
    private readonly byte[] _b;
    private int _p;
    private readonly int _end;
    public Pb(byte[] b, int start, int end) { _b = b; _p = start; _end = end; }

    public bool Next(out int field, out int wire)
    {
        field = wire = 0;
        if (_p >= _end) return false;
        var tag = Varint();
        field = (int)(tag >> 3);
        wire = (int)(tag & 7);
        return field > 0;
    }

    public ulong Varint()
    {
        ulong r = 0;
        for (var shift = 0; shift < 70 && _p < _end; shift += 7)
        {
            var b = _b[_p++];
            r |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return r;
        }
        return r;
    }

    public float Float()
    {
        if (_p + 4 > _end) { _p = _end; return 0; }
        var v = BitConverter.ToSingle(_b, _p);
        _p += 4;
        return float.IsFinite(v) ? v : 0;
    }

    public double Double()
    {
        if (_p + 8 > _end) { _p = _end; return 0; }
        var v = BitConverter.ToDouble(_b, _p);
        _p += 8;
        return double.IsFinite(v) ? v : 0;
    }

    public Pb Sub()
    {
        var len = (int)Math.Min(Varint(), (ulong)(_end - _p));
        var s = new Pb(_b, _p, _p + len);
        _p += len;
        return s;
    }

    public string Str()
    {
        var len = (int)Math.Min(Varint(), (ulong)(_end - _p));
        var s = Encoding.UTF8.GetString(_b, _p, len);
        _p += len;
        return s;
    }

    public bool Bool() => Varint() != 0;
    public int Int() => (int)Varint();

    /// <summary>Lit un nombre à virgule (fixe 32 bits) en tolérant un autre type.</summary>
    public float F(int wire) { if (wire == 5) return Float(); Skip(wire); return 0; }

    public void Skip(int wire)
    {
        switch (wire)
        {
            case 0: Varint(); break;
            case 1: _p = Math.Min(_end, _p + 8); break;
            case 2: { var len = (int)Math.Min(Varint(), (ulong)(_end - _p)); _p += len; break; }
            case 5: _p = Math.Min(_end, _p + 4); break;
            default: _p = _end; break;   // type inconnu : on abandonne ce message
        }
    }

    public bool AtEnd => _p >= _end;
}

/// <summary>Décodage d'une réponse « TelemetryStreamResponse » (sc.game.telemetry.v1).</summary>
internal static class TelemetryDecoder
{
    public static TelemetryFrame Decode(byte[] buf, int len)
    {
        var f = new TelemetryFrame();
        var r = new Pb(buf, 0, len);
        while (r.Next(out var n, out var w))
        {
            if (w != 2) { r.Skip(w); continue; }
            var s = r.Sub();
            switch (n)
            {
                case 1: Header(s, f); break;
                case 3: VehicleFrame(s, f); break;
                case 4: Weapons(s, f); break;
                case 6: Actor(s, f); break;
                case 9: Game(s, f); break;
            }
        }
        return f;
    }

    private static void Header(Pb r, TelemetryFrame f)
    {
        while (r.Next(out var n, out var w))
            if (n == 1 && w == 0) f.Sequence = r.Varint(); else r.Skip(w);
    }

    private static void Game(Pb r, TelemetryFrame f)
    {
        while (r.Next(out var n, out var w))
        {
            if (n == 1 && w == 0) f.GameState = r.Int();
            else if (n == 2 && w == 0) f.MenuOpen = r.Bool();
            else if (n == 3 && w == 2) f.GameMode = r.Str();
            else if (n == 5 && w == 2) Debug(r.Sub(), f);
            else r.Skip(w);
        }
    }

    private static void Debug(Pb r, TelemetryFrame f)
    {
        while (r.Next(out var n, out var w))
        {
            if (n == 1) f.Fps = r.F(w);
            else if (n == 7 && w == 2)
            {
                var s = r.Sub();
                while (s.Next(out var m, out var x)) { if (m == 1) f.PingMs = s.F(x); else if (m == 2) f.PacketLoss = s.F(x); else s.Skip(x); }
            }
            else if (n == 8 && w == 2)
            {
                var s = r.Sub();
                while (s.Next(out var m, out var x)) { if (m == 1) f.ServerFps = s.F(x); else s.Skip(x); }
            }
            else if (n == 11 && w == 2) f.Shard = r.Str();
            else r.Skip(w);
        }
    }

    private static (float? Cur, float? Max) Gauge(Pb r)
    {
        float? c = null, m = null;
        while (r.Next(out var n, out var w))
        {
            if (n == 1) c = r.F(w);
            else if (n == 2) m = r.F(w);
            else r.Skip(w);
        }
        return (c ?? 0, m);
    }

    /// <summary>0 indisponible, 1 disponible mais inactif, 2 actif.</summary>
    private static int Availability(Pb r)
    {
        bool enabled = false, active = false;
        while (r.Next(out var n, out var w))
        {
            if (n == 1 && w == 0) enabled = r.Bool();
            else if (n == 2 && w == 0) active = r.Bool();
            else r.Skip(w);
        }
        return !enabled ? 0 : active ? 2 : 1;
    }

    private static TelemetryLocation Location(Pb r)
    {
        var l = new TelemetryLocation();
        while (r.Next(out var n, out var w))
        {
            if (n == 1 && w == 2) l.Id = r.Str();
            else if (n == 2 && w == 2) l.Name = r.Str();
            else r.Skip(w);
        }
        return l;
    }

    private static void VehicleFrame(Pb r, TelemetryFrame f)
    {
        while (r.Next(out var n, out var w))
            if (n == 2 && w == 2) VehicleState(r.Sub(), f); else r.Skip(w);
    }

    private static void VehicleState(Pb r, TelemetryFrame f)
    {
        while (r.Next(out var n, out var w))
        {
            switch (n)
            {
                case 1 when w == 2: f.ShipName = r.Str(); break;
                case 2 when w == 2: f.ShipClass = r.Str(); break;
                case 3 when w == 2: f.Manufacturer = r.Str(); break;
                case 4 when w == 0: f.VehicleType = r.Int(); break;
                case 5 when w == 0: f.Lights = r.Bool(); break;
                case 6 when w == 2:
                    {
                        var d = r.Sub();
                        while (d.Next(out var m, out var x))
                        {
                            if (m == 1 && x == 0) f.DoorOpen = d.Int();
                            else if (m == 2 && x == 0) f.DoorLock = d.Int();
                            else d.Skip(x);
                        }
                        break;
                    }
                case 7 when w == 2:
                    {
                        var a = r.Sub();
                        while (a.Next(out var m, out var x))
                        {
                            var key = m switch { 1 => "pwr", 2 => "wpn", 3 => "thr", 4 => "shld", 5 => "cool", 6 => "qdrv", 7 => "radr", 8 => "prox", 9 => "hit", 10 => "misl", _ => null };
                            if (key != null && x == 0) f.Annunciators[key] = a.Int(); else a.Skip(x);
                        }
                        break;
                    }
                case 8 when w == 2: Flight(r.Sub(), f); break;
                case 9 when w == 2: Power(r.Sub(), f); break;
                case 10 when w == 2: Shields(r.Sub(), f); break;
                case 11: f.Hull = r.F(w); break;
                case 12 when w == 2: MasterMode(r.Sub(), f); break;
                case 13 when w == 2: Quantum(r.Sub(), f); break;
                default: r.Skip(w); break;
            }
        }
    }

    private static void Flight(Pb r, TelemetryFrame f)
    {
        while (r.Next(out var n, out var w))
        {
            if (w != 2) { r.Skip(w); continue; }
            var s = r.Sub();
            if (n == 1)
                while (s.Next(out var m, out var x))
                {
                    if (m == 1 && x == 0) f.Landed = s.Bool();
                    else if (m == 2 && x == 0) f.Gear = s.Int();
                    else if (m == 3 && x == 0) f.Vtol = s.Int();
                    else if (m == 4 && x == 0) f.Transformation = s.Int();
                    else s.Skip(x);
                }
            else if (n == 2)
                while (s.Next(out var m, out var x))
                {
                    var name = m switch
                    {
                        1 => "couple", 3 => "compensation_gravite", 4 => "limiteur_g", 5 => "croisiere",
                        7 => "limiteur_vitesse", 8 => "assistance_proximite", 9 => "assistance_atterrissage", _ => null
                    };
                    if (name != null && x == 2) f.Assists[name] = Availability(s.Sub());
                    else s.Skip(x);
                }
            else if (n == 3)
                while (s.Next(out var m, out var x))
                {
                    switch (m)
                    {
                        case 1: f.Speed = s.F(x); break;
                        case 2: f.Hydrogen = s.F(x); break;
                        case 3: f.QuantumFuel = s.F(x); break;
                        case 4 when x == 2: { var (c, mx) = Gauge(s.Sub()); f.GCurrent = c; f.GMax = mx; break; }
                        case 5 when x == 2:
                            {
                                var b = s.Sub();
                                while (b.Next(out var k, out var y))
                                {
                                    if (k == 3) f.BoostReserve = b.F(y);
                                    else if (k == 1 && y == 0) f.BoostEngaged = b.Bool();
                                    else b.Skip(y);
                                }
                                break;
                            }
                        case 6: f.Altitude = s.F(x); break;
                        case 7: f.RadarAltitude = s.F(x); break;
                        case 9: f.AirDensity = s.F(x); break;
                        case 8: f.VerticalSpeed = s.F(x); break;
                        case 10: f.Heading = s.F(x); break;
                        default: s.Skip(x); break;
                    }
                }
        }
    }

    private static void Power(Pb r, TelemetryFrame f)
    {
        while (r.Next(out var n, out var w))
        {
            var name = n switch
            {
                1 => "centrales", 2 => "moteurs", 3 => "armes", 4 => "refroidisseurs", 5 => "survie",
                6 => "gravite", 7 => "capteurs", 8 => "generateurs_boucliers", 9 => "emetteurs_boucliers", _ => null
            };
            if (name != null && w == 0) f.Power[name] = r.Bool(); else r.Skip(w);
        }
    }

    private static void Shields(Pb r, TelemetryFrame f)
    {
        f.ShieldLevel ??= 0;
        while (r.Next(out var n, out var w))
        {
            if (n == 1) f.ShieldLevel = r.F(w);
            else if (n == 2 && w == 2)
            {
                var s = r.Sub();   // nombres « packed »
                while (!s.AtEnd) f.ShieldFaces.Add(s.Float());
            }
            else if (n == 2 && w == 5) f.ShieldFaces.Add(r.Float());
            else r.Skip(w);
        }
    }

    private static void MasterMode(Pb r, TelemetryFrame f)
    {
        while (r.Next(out var n, out var w))
        {
            if (n == 1 && w == 0) f.MasterMode = r.Int();
            else if (n == 2 && w == 0) f.Spooled = r.Bool();
            else r.Skip(w);
        }
    }

    private static void Quantum(Pb r, TelemetryFrame f)
    {
        while (r.Next(out var n, out var w))
        {
            switch (n)
            {
                case 1 when w == 0: f.QtState = r.Int(); break;
                case 2: f.QtSpool = r.F(w); break;
                case 4 when w == 2: { var l = Location(r.Sub()); f.QtDestination = string.IsNullOrWhiteSpace(l.Name) ? l.Id : l.Name; break; }
                case 5: f.QtEta = r.F(w); break;
                case 6 when w == 1: f.QtRemaining = r.Double(); break;
                default: r.Skip(w); break;
            }
        }
    }

    private static void Weapons(Pb r, TelemetryFrame f)
    {
        while (r.Next(out var n, out var w))
        {
            if (n == 3 && w == 2) { f.WeaponPreset = r.Str(); continue; }
            if (w != 2) { r.Skip(w); continue; }
            var s = r.Sub();
            if (n == 1)
                while (s.Next(out var m, out var x)) { if (m == 8 && x == 0) f.GimbalsLocked = s.Bool(); else s.Skip(x); }
            else if (n == 4)
            {
                string name = ""; var powered = false;
                while (s.Next(out var m, out var x))
                {
                    if (m == 1 && x == 2) name = s.Str();
                    else if (m == 2 && x == 0) powered = s.Bool();
                    else s.Skip(x);
                }
                if (name.Length > 0) f.Weapons.Add((name, powered));
            }
            else if (n == 5)
            {
                int type = 0; uint amount = 0;
                while (s.Next(out var m, out var x))
                {
                    if (m == 1 && x == 0) type = s.Int();
                    else if (m == 2 && x == 0) amount = (uint)s.Varint();
                    else s.Skip(x);
                }
                if (type == 1) f.Decoys = amount; else if (type == 2) f.Noise = amount;
            }
        }
    }

    private static void Actor(Pb r, TelemetryFrame f)
    {
        while (r.Next(out var n, out var w))
        {
            if (w != 2) { r.Skip(w); continue; }
            var s = r.Sub();
            if (n == 1) Vitals(s, f);
            else if (n == 2) ActorState(s, f);
            else if (n == 3)
                while (s.Next(out var m, out var x))
                {
                    if (m == 1) f.ExternalTemp = s.F(x);
                    else if (m == 2) f.Radiation = s.F(x);
                    else if (m == 3 && x == 0) f.Breathable = s.Bool();
                    else s.Skip(x);
                }
        }
    }

    private static void Vitals(Pb r, TelemetryFrame f)
    {
        while (r.Next(out var n, out var w))
        {
            if (w == 2 && n is >= 1 and <= 5)
            {
                var (c, m) = Gauge(r.Sub());
                switch (n)
                {
                    case 1: f.HealthCur = c; f.HealthMax = m; break;
                    case 2: f.OxygenCur = c; f.OxygenMax = m; break;
                    case 3: f.HungerCur = c; f.HungerMax = m; break;
                    case 4: f.ThirstCur = c; f.ThirstMax = m; break;
                    case 5: f.BodyTemp = c; break;
                }
            }
            else if (n == 7) f.HeartRate = r.F(w);
            else if (n == 8) f.Gravity = r.F(w);
            else if (n == 9) f.Pressure = r.F(w);
            else if (n == 10 && w == 0) f.Intoxication = (int)r.Varint();
            else r.Skip(w);
        }
    }

    private static void ActorState(Pb r, TelemetryFrame f)
    {
        while (r.Next(out var n, out var w))
        {
            switch (n)
            {
                case 1 when w == 0: f.Locomotion = r.Int(); break;
                case 2 when w == 0: f.CrewRole = r.Int(); break;
                case 3 when w == 2: f.SeatName = r.Str(); break;
                case 4 when w == 0: f.Balance = (long)r.Varint(); break;   // affiché seulement sur ce PC
                case 5 when w == 0: f.OperatorMode = r.Int(); break;
                case 8 when w == 0: f.CrimeStat = (uint)r.Varint(); break;
                case 6 when w == 2:
                    {
                        var s = r.Sub();
                        while (s.Next(out var m, out var x))
                        {
                            if (m == 1 && x == 2) f.Location.Add(Location(s.Sub()));
                            else if (m == 2 && x == 2) { var j = Location(s.Sub()); f.Jurisdiction = string.IsNullOrWhiteSpace(j.Name) ? j.Id : j.Name; }
                            else if (m == 3 && x == 0) f.Armistice = s.Bool();
                            else s.Skip(x);
                        }
                        break;
                    }
                case 7 when w == 2:
                    {
                        var s = r.Sub();
                        while (s.Next(out var m, out var x))
                        {
                            if (m == 2 && x == 2)
                            {
                                var d = s.Sub();
                                while (d.Next(out var k, out var y))
                                {
                                    if (k == 2 && y == 2) f.ContractTitle = d.Str();
                                    else if (k == 4 && y == 2)
                                    {
                                        var o = d.Sub();
                                        while (o.Next(out var q, out var z)) { if (q == 1 && z == 2) f.ContractObjective = o.Str(); else o.Skip(z); }
                                    }
                                    else d.Skip(y);
                                }
                            }
                            else s.Skip(x);
                        }
                        break;
                    }
                case 9 when w == 2: f.PlayerName = r.Str(); break;
                default: r.Skip(w); break;
            }
        }
    }
}

public enum TelemetryStatus { Off, WaitingGame, WaitingTelemetry, BadPassphrase, Connected }

/// <summary>
/// Connexion au service local du jeu (gRPC sur HTTP/2, 127.0.0.1). Reconnexion automatique.
/// Le port est lu dans Game.log (« Local services server is running on 127.0.0.1:2942 »).
/// </summary>
public sealed partial class TelemetryClient : IDisposable
{
    private const string StreamPath = "/sc.game.telemetry.v1.GameTelemetryService/TelemetryStream";
    private const int DefaultPort = 2942;

    private CancellationTokenSource? _cts;
    private volatile TelemetryFrame? _latest;
    private Func<IEnumerable<string>>? _logs;
    private Func<string?>? _manualPassphrase;

    /// <summary>D'où vient la phrase de passe utilisée : « jeu », « manuelle » ou null (aucune).</summary>
    public string? PassphraseSource { get; private set; }
    private readonly Dictionary<string, (string Key, long Pos, int? Port)> _scan = new();

    public TelemetryStatus Status { get; private set; } = TelemetryStatus.Off;
    public string? Endpoint { get; private set; }
    public long FrameCount { get; private set; }
    public DateTime? LastFrameAt { get; private set; }

    /// <summary>Dernière image reçue depuis moins de 3 s (sinon null).</summary>
    public TelemetryFrame? Latest
    {
        get
        {
            var l = _latest;
            return l != null && Status == TelemetryStatus.Connected && DateTime.UtcNow - l.At < TimeSpan.FromSeconds(3) ? l : null;
        }
    }

    public event Action? StatusChanged;

    static TelemetryClient()
    {
        AppContext.SetSwitch("System.Net.Http.SocketsHttpHandler.Http2UnencryptedSupport", true);
    }

    /// <param name="logs">Journaux Game.log à surveiller pour trouver le port.</param>
    public void Start(Func<IEnumerable<string>> logs, Func<string?> manualPassphrase)
    {
        if (_cts != null) return;
        _logs = logs;
        _manualPassphrase = manualPassphrase;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        _ = Task.Run(() => LoopAsync(token));
    }

    public void Stop()
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = null;
        _latest = null;
        SetStatus(TelemetryStatus.Off);
    }

    private void SetStatus(TelemetryStatus s)
    {
        if (Status == s) return;
        Status = s;
        try { StatusChanged?.Invoke(); } catch { /* sans importance */ }
    }

    private static bool GameRunning()
    {
        try
        {
            var ps = System.Diagnostics.Process.GetProcessesByName("StarCitizen");
            foreach (var p in ps) p.Dispose();
            return ps.Length > 0;
        }
        catch { return true; }
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        var fails = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!GameRunning())
                {
                    SetStatus(TelemetryStatus.WaitingGame);
                    fails = 0;
                    await Task.Delay(5000, ct);
                    continue;
                }
                var (found, channel) = FindPort();
                var port = found ?? DefaultPort;
                var pass = Passphrase(channel);
                if (Status is not (TelemetryStatus.Connected or TelemetryStatus.BadPassphrase)) SetStatus(TelemetryStatus.WaitingTelemetry);
                await StreamAsync(port, pass, ct);
                fails = 0;
            }
            catch (PassphraseException)
            {
                _latest = null;
                SetStatus(TelemetryStatus.BadPassphrase);
                fails++;
                if (fails == 1 || fails % 30 == 0) Diagnostic.Log($"Télémétrie : phrase de passe refusée par le jeu (source : {PassphraseSource ?? "aucune"})");
                try { await Task.Delay(5000, ct); } catch { break; }
                continue;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                fails++;
                if (fails == 1 || fails % 30 == 0) Diagnostic.Log("Télémétrie : " + ex.Message);
            }
            _latest = null;
            SetStatus(GameRunning() ? TelemetryStatus.WaitingTelemetry : TelemetryStatus.WaitingGame);
            try { await Task.Delay(fails > 10 ? 10000 : 3000, ct); } catch { break; }
        }
    }

    private sealed class PassphraseException : Exception { }

    /// <summary>
    /// Phrase de passe exigée par le jeu (Options > Comms, FOIP, VR &amp; Head Tracking).
    /// Comme le module Stream Deck officiel de CIG, on la lit dans le profil du joueur
    /// (USER\Client\…\Profiles\default\attributes.xml) ; sinon celle saisie dans les réglages.
    /// </summary>
    private string? Passphrase(string? channel)
    {
        var manual = _manualPassphrase?.Invoke();
        if (!string.IsNullOrWhiteSpace(manual)) { PassphraseSource = "manuelle"; return manual.Trim(); }
        var fromGame = TelemetrySetup.ReadPassphrase(channel) ?? TelemetrySetup.ReadCfgPassphrase(channel);
        PassphraseSource = fromGame != null ? "jeu" : null;
        return fromGame;
    }

    // 16 UNAUTHENTICATED : phrase absente ou fausse ; 7 PERMISSION_DENIED ; 8 RESOURCE_EXHAUSTED : trop d'essais ratés
    private static bool IsAuthError(string? code) => code is "16" or "7" or "8";

    private async Task StreamAsync(int port, string? passphrase, CancellationToken ct)
    {
        using var handler = new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(3), UseProxy = false };
        using var http = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}{StreamPath}")
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionExact,
            Content = new ByteArrayContent(new byte[5])   // message vide, sans compression
        };
        req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/grpc");
        req.Headers.TryAddWithoutValidation("te", "trailers");
        // Documentation officielle (developers.robertsspaceindustries.com) : « authorization: Bearer <phrase> » à chaque appel
        if (!string.IsNullOrEmpty(passphrase)) req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", passphrase);

        using var res = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (res.StatusCode != HttpStatusCode.OK) throw new IOException($"réponse {(int)res.StatusCode}");
        if (res.Headers.TryGetValues("grpc-status", out var st) && st.FirstOrDefault() is string code && code != "0")
        {
            if (IsAuthError(code)) throw new PassphraseException();
            throw new IOException($"service refusé (grpc-status {code})");
        }

        Endpoint = $"127.0.0.1:{port}";
        await using var stream = await res.Content.ReadAsStreamAsync(ct);
        var head = new byte[5];
        var buf = new byte[64 * 1024];
        using var inflated = new MemoryStream(64 * 1024);
        while (!ct.IsCancellationRequested)
        {
            if (!await FillAsync(stream, head, 5, ct))   // flux terminé (jeu fermé, ou refus en fin de flux)
            {
                if (res.TrailingHeaders.TryGetValues("grpc-status", out var tr) && IsAuthError(tr.FirstOrDefault())) throw new PassphraseException();
                return;
            }
            var compressed = head[0] == 1;
            var len = (head[1] << 24) | (head[2] << 16) | (head[3] << 8) | head[4];
            if (len < 0 || len > 16 * 1024 * 1024) throw new IOException("message trop grand");
            if (buf.Length < len) buf = new byte[len];
            if (!await FillAsync(stream, buf, len, ct)) return;

            byte[] data = buf; var size = len;
            if (compressed)
            {
                inflated.SetLength(0);
                using (var gz = new GZipStream(new MemoryStream(buf, 0, len), CompressionMode.Decompress)) await gz.CopyToAsync(inflated, ct);
                data = inflated.GetBuffer(); size = (int)inflated.Length;   // tampon réutilisé d'une image à l'autre
            }
            var frame = TelemetryDecoder.Decode(data, size);
            _latest = frame;
            FrameCount++;
            LastFrameAt = DateTime.UtcNow;
            SetStatus(TelemetryStatus.Connected);
        }
    }

    private static async Task<bool> FillAsync(Stream s, byte[] buf, int count, CancellationToken ct)
    {
        var got = 0;
        while (got < count)
        {
            var n = await s.ReadAsync(buf.AsMemory(got, count - got), ct);
            if (n == 0) return false;
            got += n;
        }
        return true;
    }

    /* ------------------------------------------------- port dans Game.log */
    [GeneratedRegex(@"Local services server is running on [0-9.]+:(?<port>\d{2,5})")]
    private static partial Regex PortRe();

    /// <summary>Port annoncé dans le Game.log le plus récent, et le dossier de cette version du jeu.</summary>
    private (int? Port, string? Channel) FindPort()
    {
        int? best = null;
        string? bestChannel = null, newest = null;
        DateTime bestTime = DateTime.MinValue, newestTime = DateTime.MinValue;
        foreach (var path in _logs?.Invoke() ?? Enumerable.Empty<string>())
        {
            try
            {
                if (!File.Exists(path)) continue;
                var info = new FileInfo(path);
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var head = new byte[Math.Min(160, fs.Length)];
                fs.Read(head, 0, head.Length);
                var key = Encoding.UTF8.GetString(head).Split('\n')[0];
                _scan.TryGetValue(path, out var prev);
                if (prev.Key != key || fs.Length < prev.Pos) prev = (key, 0, null);
                if (fs.Length > prev.Pos)
                {
                    fs.Seek(prev.Pos, SeekOrigin.Begin);
                    var len = (int)Math.Min(fs.Length - prev.Pos, 32 * 1024 * 1024);
                    var bytes = new byte[len];
                    var read = fs.Read(bytes, 0, len);
                    // On ne garde pas une ligne coupée : on reprend après le dernier retour à la ligne
                    var cut = Array.LastIndexOf(bytes, (byte)'\n', Math.Max(0, read - 1));
                    var usable = cut >= 0 ? Encoding.UTF8.GetString(bytes, 0, cut + 1) : "";
                    foreach (Match m in PortRe().Matches(usable))
                        if (int.TryParse(m.Groups["port"].Value, out var p) && p is >= 1024 and <= 65535) prev.Port = p;
                    prev.Pos += cut + 1;
                }
                _scan[path] = prev;
                if (info.LastWriteTimeUtc > newestTime) { newest = System.IO.Path.GetDirectoryName(path); newestTime = info.LastWriteTimeUtc; }
                if (prev.Port is int port && info.LastWriteTimeUtc > bestTime) { best = port; bestTime = info.LastWriteTimeUtc; bestChannel = System.IO.Path.GetDirectoryName(path); }
            }
            catch { /* fichier indisponible */ }
        }
        return (best, bestChannel ?? newest);
    }

    public void Dispose() => Stop();
}

/// <summary>Activation dans le jeu : une ligne dans user.cfg de chaque version installée (LIVE, PTU…).</summary>
public static partial class TelemetrySetup
{
    public const string Line = "server.game.telemetry.enabled = 1";
    private const string EnvName = "GRPC_CLIENT_SERVER_ENABLED";
    private static readonly string[] Channels = { "LIVE", "PTU", "EPTU", "TECH-PREVIEW", "HOTFIX" };

    [GeneratedRegex(@"^\s*server\.game\.telemetry\.enabled\s*=", RegexOptions.IgnoreCase)]
    private static partial Regex KeyRe();
    [GeneratedRegex(@"^\s*server\.game\.telemetry\.enabled\s*=\s*(1|true)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex OnRe();

    public sealed record Result(List<string> Done, List<string> Failed, List<string> Folders);

    /// <summary>Dossiers des versions installées (…\StarCitizen\LIVE, …\PTU).</summary>
    public static List<string> ChannelFolders(string? configuredLog)
    {
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var log in new[] { configuredLog }.Concat(LogWatcher.DefaultPaths))
        {
            if (string.IsNullOrWhiteSpace(log)) continue;
            var dir = System.IO.Path.GetDirectoryName(log);
            var root = dir != null ? System.IO.Path.GetDirectoryName(dir) : null;
            if (root != null && Directory.Exists(root)) roots.Add(root);
        }
        var list = new List<string>();
        foreach (var root in roots)
            foreach (var ch in Channels)
            {
                var d = System.IO.Path.Combine(root, ch);
                if (Directory.Exists(d) && (Directory.Exists(System.IO.Path.Combine(d, "Bin64")) || File.Exists(System.IO.Path.Combine(d, "Game.log"))))
                    list.Add(d);
            }
        return list;
    }

    /// <summary>Journaux Game.log des versions installées.</summary>
    public static IEnumerable<string> GameLogs(string? configuredLog)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(configuredLog)) set.Add(configuredLog);
        foreach (var d in ChannelFolders(configuredLog)) set.Add(System.IO.Path.Combine(d, "Game.log"));
        return set;
    }

    /// <summary>Phrase de passe de la télémétrie, lue dans le profil du joueur de cette version du jeu.</summary>
    public static string? ReadPassphrase(string? channel)
    {
        if (string.IsNullOrWhiteSpace(channel)) return null;
        try
        {
            var client = System.IO.Path.Combine(channel, "USER", "Client");
            if (!Directory.Exists(client)) return null;
            var files = Directory.GetDirectories(client)
                .Select(d => System.IO.Path.Combine(d, "Profiles", "default", "attributes.xml"))
                .Where(File.Exists)
                .OrderByDescending(File.GetLastWriteTimeUtc);
            foreach (var f in files)
            {
                var doc = System.Xml.Linq.XDocument.Load(f);
                var value = doc.Descendants()
                    .Where(e => string.Equals((string?)e.Attribute("name"), "GameTelemetryPassphrase", StringComparison.OrdinalIgnoreCase))
                    .Select(e => (string?)e.Attribute("value"))
                    .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
                if (value != null) return value.Trim();
            }
        }
        catch { /* profil illisible */ }
        return null;
    }

    [GeneratedRegex(@"^\s*server\.game\.telemetry\.passphrase\s*=\s*(?<v>.+?)\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex PassCfgRe();

    /// <summary>Phrase de passe fixée par le joueur dans user.cfg (server.game.telemetry.passphrase), s'il y en a une.</summary>
    public static string? ReadCfgPassphrase(string? channel)
    {
        if (string.IsNullOrWhiteSpace(channel)) return null;
        try
        {
            var cfg = System.IO.Path.Combine(channel, "user.cfg");
            if (!File.Exists(cfg)) return null;
            foreach (var l in File.ReadAllLines(cfg))
            {
                var m = PassCfgRe().Match(l);
                if (m.Success) return m.Groups["v"].Value.Trim('"', ' ');
            }
        }
        catch { /* fichier illisible */ }
        return null;
    }

    public static bool IsEnabledIn(string folder)
    {
        try
        {
            var cfg = System.IO.Path.Combine(folder, "user.cfg");
            return File.Exists(cfg) && File.ReadAllLines(cfg).Any(l => OnRe().IsMatch(l));
        }
        catch { return false; }
    }

    public static Result Enable(string? configuredLog, Settings settings)
    {
        var folders = ChannelFolders(configuredLog);
        var done = new List<string>();
        var failed = new List<string>();
        foreach (var d in folders)
        {
            try
            {
                var cfg = System.IO.Path.Combine(d, "user.cfg");
                var lines = File.Exists(cfg) ? File.ReadAllLines(cfg).ToList() : new List<string>();
                if (lines.Any(l => OnRe().IsMatch(l))) { done.Add(d); continue; }
                // Copie de l'ancien fichier, une seule fois
                var backup = cfg + ".parallax-sauvegarde";
                if (File.Exists(cfg) && !File.Exists(backup)) File.Copy(cfg, backup);
                lines.RemoveAll(l => KeyRe().IsMatch(l));
                lines.Add(Line);
                File.WriteAllLines(cfg, lines, new UTF8Encoding(false));
                done.Add(d);
            }
            catch (Exception ex)
            {
                Diagnostic.Log($"Télémétrie : écriture impossible dans {d} : {ex.Message}");
                failed.Add(d);
            }
        }
        // Anciennes versions du jeu (avant 5.0) : variable d'environnement de l'utilisateur
        try
        {
            if (Environment.GetEnvironmentVariable(EnvName, EnvironmentVariableTarget.User) == null)
            {
                Environment.SetEnvironmentVariable(EnvName, "true", EnvironmentVariableTarget.User);
                settings.TelemetryEnvSet = true;
            }
        }
        catch { /* sans importance */ }
        return new Result(done, failed, folders);
    }

    public static Result Disable(string? configuredLog, Settings settings)
    {
        var folders = ChannelFolders(configuredLog);
        var done = new List<string>();
        var failed = new List<string>();
        foreach (var d in folders)
        {
            try
            {
                var cfg = System.IO.Path.Combine(d, "user.cfg");
                if (!File.Exists(cfg)) continue;
                var lines = File.ReadAllLines(cfg).ToList();
                if (lines.RemoveAll(l => KeyRe().IsMatch(l)) > 0) File.WriteAllLines(cfg, lines, new UTF8Encoding(false));
                done.Add(d);
            }
            catch { failed.Add(d); }
        }
        try
        {
            if (settings.TelemetryEnvSet)
            {
                Environment.SetEnvironmentVariable(EnvName, null, EnvironmentVariableTarget.User);
                settings.TelemetryEnvSet = false;
            }
        }
        catch { /* sans importance */ }
        return new Result(done, failed, folders);
    }
}
