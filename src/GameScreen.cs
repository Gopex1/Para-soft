using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ParallaxSignature;

/// <summary>
/// Écran sur lequel tourne Star Citizen. Avec plusieurs écrans, le jeu n'est pas forcément
/// sur l'écran principal : on lit et on affiche là où se trouve la fenêtre du jeu.
/// </summary>
public static class GameScreen
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    /// <summary>Fenêtre du jeu (null si le jeu n'est pas lancé).</summary>
    public static IntPtr GameWindow()
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("StarCitizen"))
            {
                using (p)
                {
                    if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle;
                }
            }
        }
        catch { /* accès refusé : on se rabat sur la fenêtre active */ }
        return IntPtr.Zero;
    }

    public static Screen Current()
    {
        var game = GameWindow();
        if (game != IntPtr.Zero) return Screen.FromHandle(game);
        var fg = GetForegroundWindow();
        if (fg != IntPtr.Zero && fg != MainWindowHandle) return Screen.FromHandle(fg);
        return Screen.PrimaryScreen ?? Screen.AllScreens[0];
    }

    public static Rectangle Bounds() => Current().Bounds;

    /// <summary>Fenêtre du programme, pour ne pas la prendre pour le jeu.</summary>
    public static IntPtr MainWindowHandle { get; set; }

    public static string Describe()
    {
        var s = Current();
        var game = GameWindow() != IntPtr.Zero ? "jeu trouvé" : "jeu NON trouvé";
        return $"{game} · écran {s.DeviceName} {s.Bounds.Width}x{s.Bounds.Height} en ({s.Bounds.X},{s.Bounds.Y})"
             + (s.Primary ? " (principal)" : " (secondaire)") + $" · {Screen.AllScreens.Length} écran(s)";
    }
}
