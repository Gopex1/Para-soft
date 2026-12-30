using System.Text.Json;

namespace ParallaxSignature;

/// <summary>Zone de l'écran où apparaît la signature, en pixels réels de l'écran principal.</summary>
public sealed class ZoneRect
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    // Taille de l'écran au moment du ciblage : si la résolution change, la zone suit.
    public int ScreenWidth { get; set; }
    public int ScreenHeight { get; set; }

    public Rectangle ToScreen(Rectangle screen)
    {
        if (ScreenWidth <= 0 || ScreenHeight <= 0 || (screen.Width == ScreenWidth && screen.Height == ScreenHeight))
            return new Rectangle(screen.X + X, screen.Y + Y, Width, Height);
        var sx = screen.Width / (double)ScreenWidth;
        var sy = screen.Height / (double)ScreenHeight;
        return new Rectangle(screen.X + (int)(X * sx), screen.Y + (int)(Y * sy), Math.Max(8, (int)(Width * sx)), Math.Max(8, (int)(Height * sy)));
    }
}

/// <summary>Bouton de joystick / manette associé à une action.</summary>
public sealed class JoyBinding
{
    public string Id { get; set; } = "";      // « VID_231D&PID_0200:12 »
    public string Label { get; set; } = "";   // « VKB Gladiator · bouton 12 »
}

/// <summary>Zone ciblée pour un vaisseau : la signature n'est pas au même endroit selon le cockpit.</summary>
public sealed class ShipZone
{
    public string Ship { get; set; } = "";     // "" = vaisseau inconnu
    public ZoneRect Zone { get; set; } = new();
    public DateTime LastUsed { get; set; } = DateTime.UtcNow;
    public bool Verified { get; set; } = true;  // false : ajoutée sans qu'un nombre y ait été lu
}

/// <summary>Réglages, enregistrés dans %AppData%\ParallaxSignature\settings.json.</summary>
public sealed class Settings
{
    public int ReadKey { get; set; } = (int)Keys.F9;
    public int ReadModifiers { get; set; }
    public int ZoneKey { get; set; } = (int)Keys.F9;
    public int ZoneModifiers { get; set; } = HotkeyWindow.MOD_CONTROL;
    public int RefineryKey { get; set; } = (int)Keys.F10;
    public int RefineryModifiers { get; set; } = HotkeyWindow.MOD_CONTROL;
    public int ValueKey { get; set; } = (int)Keys.F11;
    public int ValueModifiers { get; set; } = HotkeyWindow.MOD_CONTROL;
    public int ValueZoneKey { get; set; } = (int)Keys.F11;
    public int ValueZoneModifiers { get; set; } = HotkeyWindow.MOD_CONTROL | HotkeyWindow.MOD_SHIFT;
    public bool ValueAuto { get; set; } = true;
    // Alertes à la corpo (SOS et marqueurs)
    public int SosKey { get; set; } = (int)Keys.F12;
    public int SosModifiers { get; set; } = HotkeyWindow.MOD_CONTROL;
    public int CibleKey { get; set; } = (int)Keys.F9;
    public int CibleModifiers { get; set; } = HotkeyWindow.MOD_CONTROL | HotkeyWindow.MOD_SHIFT;
    public int SoinsKey { get; set; } = (int)Keys.F10;
    public int SoinsModifiers { get; set; } = HotkeyWindow.MOD_CONTROL | HotkeyWindow.MOD_SHIFT;
    public int TransportKey { get; set; } = (int)Keys.F12;
    public int TransportModifiers { get; set; } = HotkeyWindow.MOD_CONTROL | HotkeyWindow.MOD_SHIFT;
    public bool AlertsInGame { get; set; } = true;
    public int CallSoundVolume { get; set; } = 20;   // volume du son de l'appel, 0 à 100 (20 % par défaut)
    public int HelmetSoundVolume { get; set; } = 100; // volume de l'alerte casque, 0 à 100 (100 % : comme avant le réglage)
    public int SosSoundVolume { get; set; } = 20;    // volume du SOS en morse, 0 à 100 (20 % par défaut)
    // Réponse à l'appel du chef de raid (actives seulement pendant un appel)
    public int ReadyYesKey { get; set; } = (int)Keys.O;
    public int ReadyYesModifiers { get; set; } = HotkeyWindow.MOD_CONTROL | HotkeyWindow.MOD_SHIFT;
    public int ReadyNoKey { get; set; } = (int)Keys.N;
    public int ReadyNoModifiers { get; set; } = HotkeyWindow.MOD_CONTROL | HotkeyWindow.MOD_SHIFT;
    /// <summary>Boutons de joystick par action : read, zone, refinery, value, valueZone.</summary>
    public Dictionary<string, JoyBinding> Joy { get; set; } = new();                        // lecture auto du panneau RESULTS
    public string RefineMethod { get; set; } = "Dinyx Solventation";
    public List<ShipZone> ResultZones { get; set; } = new();          // panneau RESULTS, une zone par vaisseau
    public ZoneRect? Zone { get; set; }                    // ancienne zone unique (reprise dans Zones)
    public List<ShipZone> Zones { get; set; } = new();
    public const int MaxZones = 8;
    public string StarSystem { get; set; } = "";          // "" = tous les systèmes
    public string OverlayPosition { get; set; } = "top";  // top | middle | bottom
    public int OverlaySeconds { get; set; } = 7;
    public bool RefineryAlerts { get; set; } = true;
    /// <summary>Raffinages perso (page « Mes raffinages » du site) déjà signalés.</summary>
    public List<string> NotifiedPersonalRefineries { get; set; } = new();
    public string? GameLogPath { get; set; }
    public bool Diagnostic { get; set; }
    public bool StartMinimized { get; set; }
    /// <summary>Lancement avec Windows (null : pas encore réglé → activé au premier lancement).</summary>
    public bool? StartWithWindows { get; set; }
    /// <summary>Ouvrir la fenêtre quand Star Citizen démarre (sinon le programme reste discret).</summary>
    public bool OpenOnGameStart { get; set; }
    public bool? ShareStats { get; set; }   // null = pas encore demandé
    public string? Handle { get; set; }     // pseudo en jeu, lu dans Game.log

    // Télémétrie officielle du jeu
    public bool TelemetryEnabled { get; set; }
    public bool TelemetryEnvSet { get; set; }        // variable d'environnement posée par le programme
    public bool TelemetryAutoZone { get; set; } = true;
    public bool TelemetryAlerts { get; set; } = true;
    public bool TelemetryPanel { get; set; }
    public bool RaidShare { get; set; }
    public bool ShareLive { get; set; } = true;
    // Corpo en direct : statut et vaisseau choisis à la main par le joueur (licence RSI : rien n'est tiré de la télémétrie)
    public string? CorpoStatus { get; set; }
    public string? CorpoShip { get; set; }
    /// <summary>Version de l'écran « Avant de commencer » acceptée par le joueur (0 = jamais vue).</summary>
    public int DataNotice { get; set; }
    // Installer seul les nouvelles versions (jamais pendant que le jeu est ouvert)
    public bool AutoUpdate { get; set; } = true;
    /// <summary>Page « Mémoire du jeu » : suivre la quantité de mémoire prise par Star Citizen.</summary>
    public bool MemoryWatch { get; set; } = true;
    /// <summary>Seuil d'alerte en Go (0 = automatique : RAM du PC + 25 %).</summary>
    public int MemoryThreshold { get; set; }
    /// <summary>Alerte « relancez le jeu » en haut à droite de l'écran (désactivée par défaut).</summary>
    public bool MemoryOverlay { get; set; }
    /// <summary>Le membre accepte de montrer son solde aUEC à la corpo (désactivé par défaut).</summary>
    public bool ShareBalance { get; set; }
    public List<string>? CorpoCards { get; set; }   // cartes affichées pour chaque membre dans Corpo en direct (null = par défaut)        // Corpo en direct : partager son état (vie, vaisseau, lieu)
    public List<string>? TelemetryCards { get; set; }      // cartes affichées en jeu (null = sélection par défaut)
    public string TelemetryStyle { get; set; } = "mini-fond";   // mini-fond, mini-transparent, jauge-fond, jauge-transparent
    public string TelemetryCorner { get; set; } = "bas-gauche"; // bas-gauche, bas-droite, haut-gauche, haut-droite
    public int TelemetryScale { get; set; } = 100;
    public int CorpoTileScale { get; set; } = 130;   // taille des vignettes « Corpo en direct » en jeu, indépendante des autres cartes
    /// <summary>Carte « Corpo en direct » en jeu : « vignettes » (une carte par joueur) ou « raid » (liste de cadres).</summary>
    public string CorpoOverlayMode { get; set; } = "vignettes";
    public int CorpoRaidColumns { get; set; } = 2;
    public int TelemetryOpacity { get; set; } = 90;
    /// <summary>Opacité du fond des cartes de l'overlay (100 = fond plein ; le texte reste toujours net).</summary>
    public int TelemetryCardBg { get; set; } = 100;
    public Dictionary<string, float[]> TelemetryPositions { get; set; } = new();   // cartes placées librement : [x, y] en fraction de l'écran
    public string? TelemetryPassphrase { get; set; }   // seulement si le programme ne la trouve pas dans le profil du jeu

    public static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ParallaxSignature");
    private static string FilePath => Path.Combine(Folder, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static string BackupPath => Path.Combine(Folder, "settings.bak.json");
    private static readonly object SaveLock = new();

    public static Settings Load()
    {
        // 1) le fichier normal ; 2) sinon la copie de secours (fichier abîmé, ou coupé pendant une mise à jour)
        var s = TryRead(FilePath) ?? TryRead(BackupPath);
        if (s == null && File.Exists(FilePath))
        {
            // Illisible : on le garde de côté au lieu de l'écraser avec les réglages par défaut
            try { File.Copy(FilePath, Path.Combine(Folder, $"settings.abime-{DateTime.Now:yyyyMMdd-HHmmss}.json"), true); } catch { }
        }
        s ??= new Settings();
        s.Zones ??= new();
        s.ResultZones ??= new();
        s.Joy ??= new();
        s.RefineMethod ??= "Dinyx Solventation";
        if (s.Zone != null && s.Zones.Count == 0) s.Zones.Add(new ShipZone { Zone = s.Zone });
        s.Zone = null;
        // L'écran « Avant de commencer » déjà accepté reste accepté, même si les réglages ont été perdus
        s.DataNotice = Math.Max(s.DataNotice, Consent.AcceptedVersion());
        return s;
    }

    private static Settings? TryRead(string path)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return null;
                var text = File.ReadAllText(path);
                if (string.IsNullOrWhiteSpace(text)) return null;
                return JsonSerializer.Deserialize<Settings>(text);
            }
            catch (IOException) { Thread.Sleep(200); }   // encore ouvert par l'ancienne version qui se ferme
            catch { return null; }                       // contenu abîmé
        }
        return null;
    }

    public void Save()
    {
        lock (SaveLock)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                // On écrit d'abord un fichier à côté, puis on le met à la place d'un seul coup :
                // un arrêt brutal (mise à jour, PC éteint) ne laisse jamais un fichier à moitié écrit.
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, BackupPath, true);
                else File.Move(tmp, FilePath);
            }
            catch { /* dossier inaccessible : on continue sans enregistrer */ }
        }
    }

    public static string KeyLabel(int key, int modifiers)
    {
        var parts = new List<string>();
        if ((modifiers & HotkeyWindow.MOD_CONTROL) != 0) parts.Add("Ctrl");
        if ((modifiers & HotkeyWindow.MOD_ALT) != 0) parts.Add("Alt");
        if ((modifiers & HotkeyWindow.MOD_SHIFT) != 0) parts.Add("Maj");
        parts.Add(key switch
        {
            >= 0x60 and <= 0x69 => $"Pavé {key - 0x60}",
            0x6E => "Pavé ,",
            0x6A => "Pavé *", 0x6B => "Pavé +", 0x6D => "Pavé -", 0x6F => "Pavé /",
            _ => ((Keys)key).ToString()
        });
        return string.Join(" + ", parts);
    }
}
