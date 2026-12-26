using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ParallaxSignature;

/// <summary>
/// Fenêtre principale : l'interface (HTML/CSS, dans le style du site) est intégrée
/// au programme et affichée par WebView2, le moteur d'Edge présent dans Windows.
/// Fermer la fenêtre la réduit dans la barre des tâches : le programme continue d'écouter les touches.
/// </summary>
public sealed class MainWindow : Form
{
    private const string Host = "https://app.parallax.local/";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(5, 6, 7) };
    private readonly TrayApp _app;
    private bool _ready;
    public bool Quitting { get; set; }
    /// <summary>Moteur d'affichage partagé avec la fenêtre de connexion Discord.</summary>
    public CoreWebView2Environment? WebEnvironment { get; private set; }

    public event Action<string, JsonElement>? Message;

    public MainWindow(TrayApp app)
    {
        _app = app;
        Text = "Parallax Signature";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        Size = new Size(1180, 760);
        MinimumSize = new Size(920, 620);
        BackColor = Color.FromArgb(5, 6, 7);
        Controls.Add(_web);
        _ = InitAsync();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // Barre de titre sombre (Windows 10 20H1+ / Windows 11)
        var on = 1;
        if (DwmSetWindowAttribute(Handle, 20, ref on, sizeof(int)) != 0) DwmSetWindowAttribute(Handle, 19, ref on, sizeof(int));
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!Quitting && e.CloseReason == CloseReason.UserClosing)
        {
            // La croix réduit la fenêtre dans la barre des tâches (le programme reste actif)
            e.Cancel = true;
            WindowState = FormWindowState.Minimized;
            _app.NotifyHidden();
            return;
        }
        base.OnFormClosing(e);
    }

    private async Task InitAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Settings.Folder, "WebView2"));
            WebEnvironment = env;
            await _web.EnsureCoreWebView2Async(env);
            var core = _web.CoreWebView2;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            // Site de la corpo affiché dans la fenêtre : sa session doit pouvoir être gardée (protection de base contre le pistage)
            try { core.Profile.PreferredTrackingPreventionLevel = CoreWebView2TrackingPreventionLevel.Basic; } catch { /* ancien moteur WebView2 */ }
            core.AddWebResourceRequestedFilter(Host + "*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += (_, e) => Serve(env, e);
            core.WebMessageReceived += (_, e) => OnMessage(e.WebMessageAsJson);
            core.NewWindowRequested += (_, e) => { e.Handled = true; TrayApp.OpenUrl(e.Uri); };
            core.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith(Host, StringComparison.OrdinalIgnoreCase)) { e.Cancel = true; TrayApp.OpenUrl(e.Uri); }
            };
            core.Navigate(Host + "index.html");
        }
        catch (WebView2RuntimeNotFoundException)
        {
            ShowFallback("Le composant Microsoft Edge WebView2 est absent de ce PC.\n\n" +
                         "Installez « WebView2 Runtime » depuis le site de Microsoft (gratuit), puis relancez Parallax Signature.\n\n" +
                         "En attendant, le programme fonctionne depuis son icône près de l’horloge : F9 et Ctrl + F9 restent actifs.");
        }
        catch (Exception ex)
        {
            ShowFallback("Impossible d’afficher l’interface : " + ex.Message);
        }
    }

    private void ShowFallback(string text)
    {
        Controls.Clear();
        Controls.Add(new Label
        {
            Text = text, Dock = DockStyle.Fill, ForeColor = Color.Gainsboro, Font = new Font("Segoe UI", 11f),
            Padding = new Padding(40), TextAlign = ContentAlignment.MiddleCenter
        });
    }

    /// <summary>Sert les fichiers de l'interface intégrés au programme.</summary>
    private static void Serve(CoreWebView2Environment env, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var path = new Uri(e.Request.Uri).AbsolutePath.TrimStart('/');
        if (string.IsNullOrEmpty(path)) path = "index.html";
        // Hologrammes : fabriqués en mémoire à partir des fichiers du jeu de ce PC, servis seulement à cette fenêtre.
        // Le dessin peut prendre une fraction de seconde : il se fait hors du fil de l'interface.
        if (path.StartsWith("holo/", StringComparison.OrdinalIgnoreCase))
        {
            var deferral = e.GetDeferral();
            var name = path.Substring(5);
            Task.Run(() => HoloStore.Get(name)).ContinueWith(t =>
            {
                try
                {
                    var img = t.IsCompletedSuccessfully ? t.Result : null;
                    e.Response = img == null
                        ? env.CreateWebResourceResponse(null, 404, "Not Found", "")
                        : env.CreateWebResourceResponse(new MemoryStream(img), 200, "OK", $"Content-Type: {(img.Length > 4 && img[0] == 0x89 && img[1] == 0x50 ? "image/png" : "image/webp")}\nCache-Control: max-age=3600");
                }
                catch { /* fenêtre fermée entre-temps */ }
                finally { deferral.Complete(); }
            }, TaskScheduler.FromCurrentSynchronizationContext());
            return;
        }
        var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("ui/" + path);
        if (stream == null)
        {
            e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "");
            return;
        }
        var type = Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".html" => "text/html; charset=utf-8",
            ".css" => "text/css; charset=utf-8",
            ".js" => "text/javascript; charset=utf-8",
            ".png" => "image/png",
            ".svg" => "image/svg+xml",
            ".webp" => "image/webp",
            _ => "application/octet-stream"
        };
        e.Response = env.CreateWebResourceResponse(stream, 200, "OK", $"Content-Type: {type}\nCache-Control: no-store");
    }

    private void OnMessage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var type = root.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
            if (type == "ready") { _ready = true; _held.Clear(); OnShownStateChanged(); }
            Message?.Invoke(type, root.Clone());
        }
        catch { /* message illisible : ignoré */ }
    }

    // Fenêtre réduite : les mises à jour fréquentes ne sont pas envoyées à l'affichage (seule la dernière de chaque sorte
    // est gardée, puis envoyée quand la fenêtre revient). Moins de travail pour le moteur Edge pendant que l'on joue.
    private static readonly HashSet<string> Coalesced = new() { "state", "raid", "corpo", "alerts", "telemetry", "injuries", "binds", "update", "gear" };
    private readonly Dictionary<string, object> _held = new();
    private bool Hidden => !Visible || WindowState == FormWindowState.Minimized;

    /// <summary>Envoie des données à l'interface.</summary>
    public void Post(string type, object payload)
    {
        if (!_ready || _web.CoreWebView2 == null) return;
        if (Hidden && Coalesced.Contains(type)) { _held[type] = payload; return; }   // mis en forme seulement à l'envoi
        var json = JsonSerializer.Serialize(new { type, payload }, Json);
        try { _web.CoreWebView2.PostWebMessageAsJson(json); } catch { /* fenêtre en cours de fermeture */ }
    }

    private void FlushHeld()
    {
        if (_held.Count == 0 || Hidden) return;
        var held = _held.OrderBy(kv => kv.Key == "state" ? 0 : 1).ToList();
        _held.Clear();
        foreach (var (type, payload) in held) Post(type, payload);
    }

    /// <summary>Réduite : Edge libère le plus de mémoire possible. Affichée : mémoire normale et mises à jour en attente envoyées.</summary>
    private void OnShownStateChanged()
    {
        var core = _web.CoreWebView2;
        if (core == null) return;
        try { core.MemoryUsageTargetLevel = Hidden ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal; }
        catch { /* ancien moteur WebView2 */ }
        if (!Hidden) FlushHeld();
        else
        {
            // Le programme passe en arrière-plan : on compacte une fois la mémoire du programme
            System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Optimized, false, true);
        }
    }
    private FormWindowState _lastState = FormWindowState.Normal;
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (WindowState == _lastState) return;
        var wasMin = _lastState == FormWindowState.Minimized;
        _lastState = WindowState;
        if (wasMin || WindowState == FormWindowState.Minimized) OnShownStateChanged();
    }
    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        OnShownStateChanged();
    }

    public void ShowAndFocus(string? page = null)
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
        if (page != null) Post("navigate", new { page });
    }
}
