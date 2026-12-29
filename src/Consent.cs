using Microsoft.Win32;

namespace ParallaxSignature;

/// <summary>
/// Garde la trace de l'acceptation de l'écran « Avant de commencer », en dehors de settings.json :
/// une mise à jour, ou des réglages perdus, ne la redemandent plus.
/// Seule une nouvelle version de cet écran (texte changé) la redemande.
/// </summary>
internal static class Consent
{
    private const string Key = @"Software\Parallax Solutions\Parallax Signature";

    public static int AcceptedVersion()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            return k?.GetValue("DataNotice") is int v ? v : 0;
        }
        catch { return 0; }
    }

    public static void Accept(int version)
    {
        try
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            k.SetValue("DataNotice", version, RegistryValueKind.DWord);
            k.SetValue("DataNoticeAcceptedAt", DateTime.UtcNow.ToString("o"), RegistryValueKind.String);
        }
        catch { /* registre inaccessible : settings.json garde quand même la trace */ }
    }
}
