using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace ParallaxSignature;

/// <summary>
/// Niveau de droits du jeu et du programme. Quand Star Citizen tourne « en tant qu'administrateur »
/// et pas le programme, Windows (protection UIPI) empêche le programme de recevoir les touches
/// tant que le jeu est au premier plan : la touche marche hors du jeu, pas en jeu.
/// </summary>
public static class Elevation
{
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000, TOKEN_QUERY = 0x8;
    private const int TokenElevation = 20;

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(IntPtr token, int cls, out int info, int len, out int retLen);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);

    public static bool SelfIsAdmin
    {
        get
        {
            try { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
            catch { return false; }
        }
    }

    /// <summary>true : le jeu tourne en administrateur ; false : non ; null : jeu non lancé.</summary>
    public static bool? GameIsAdmin()
    {
        Process[] list;
        try { list = Process.GetProcessesByName("StarCitizen"); } catch { return null; }
        try
        {
            foreach (var p in list)
            {
                var h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, p.Id);
                if (h == IntPtr.Zero) return true;   // accès refusé : processus plus protégé que nous
                try
                {
                    // Sans droits d'administrateur, on ne peut pas lire le jeton d'un processus administrateur
                    if (!OpenProcessToken(h, TOKEN_QUERY, out var token)) return true;
                    try { return GetTokenInformation(token, TokenElevation, out var elevated, 4, out _) && elevated != 0; }
                    finally { CloseHandle(token); }
                }
                finally { CloseHandle(h); }
            }
            return null;
        }
        finally { foreach (var p in list) p.Dispose(); }
    }

    /// <summary>Relance le programme en administrateur (Windows demande la confirmation).</summary>
    public static bool RestartAsAdmin()
    {
        try
        {
            var exe = Environment.ProcessPath ?? Application.ExecutablePath;
            Process.Start(new ProcessStartInfo(exe, "--restart") { UseShellExecute = true, Verb = "runas" });
            return true;
        }
        catch { return false; }   // confirmation refusée
    }
}
