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
    private const string MutexName = "ParallaxSignature.SingleInstance";
    public const string ShowEventName = "ParallaxSignature.Show";

    [STAThread]
    private static void Main(string[] args)
    {
        var afterUpdate = args.Contains("--after-update");
        var restart = args.Contains("--restart");
        var startup = args.Contains("--startup");   // lancé avec Windows : discret, dans la barre des tâches   // relance (ex. en administrateur) : l'ancienne instance se ferme
        using var mutex = new Mutex(false, MutexName);
        bool owned;
        try
        {
            // Après une mise à jour, l'ancienne version met quelques instants à se fermer
            owned = mutex.WaitOne(afterUpdate || restart ? 20000 : 0);
        }
        catch (AbandonedMutexException)
        {
            owned = true;
        }

        if (!owned)
        {
            // Déjà lancé : on affiche simplement la fenêtre existante
            try
            {
                using var show = EventWaitHandle.OpenExisting(ShowEventName);
                show.Set();
            }
            catch
            {
                MessageBox.Show("Parallax Signature est déjà lancé.", "Parallax Signature", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return;
        }

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        Updater.CleanupOld();
        ApplicationConfiguration.Initialize();
        try
        {
            Application.Run(new TrayApp(showEvent, afterUpdate, startup));
        }
        finally
        {
            mutex.ReleaseMutex();
        }
    }
}
