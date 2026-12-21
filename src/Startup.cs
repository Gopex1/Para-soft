using Microsoft.Win32;

namespace ParallaxSignature;

/// <summary>
/// Lancement avec Windows : une entrée dans « Exécuter » de l'utilisateur (aucun droit administrateur).
/// Le programme démarre alors discrètement (--startup) et attend le jeu.
/// </summary>
public static class Startup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string Name = "Parallax Signature";

    public static void Apply(bool on)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (key == null) return;
            var exe = Environment.ProcessPath;
            if (on && !string.IsNullOrEmpty(exe))
            {
                var value = $"\"{exe}\" --startup";
                if (!string.Equals(key.GetValue(Name) as string, value, StringComparison.OrdinalIgnoreCase)) key.SetValue(Name, value);
            }
            else if (key.GetValue(Name) != null) key.DeleteValue(Name, false);
        }
        catch (Exception ex) { Diagnostic.Log("Lancement avec Windows : " + ex.Message); }
    }
}
