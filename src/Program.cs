// ==========================================================================
// PARALLAX SIGNATURE — outil de fan non officiel pour Star Citizen
// Une touche : le programme regarde la petite zone de l'écran où le scanner
// affiche la signature, lit le nombre et affiche le minerai par-dessus le jeu.
// Il ne lit que l'image affichée : ni la mémoire du jeu, ni le réseau.
// Aucune capture n'est enregistrée sur le disque (sauf mode diagnostic).
// ==========================================================================
namespace ParallaxSignature;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var mutex = new Mutex(true, "ParallaxSignature.SingleInstance", out var first);
        if (!first)
        {
            MessageBox.Show("Parallax Signature est déjà lancé : son icône est près de l’horloge Windows.",
                "Parallax Signature", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new TrayApp());
    }
}
