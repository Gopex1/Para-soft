using System.Web;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace ParallaxSignature;

/// <summary>
/// Fenêtre de connexion Discord (page officielle de Discord). Quand Discord renvoie
/// vers le site, le programme récupère le code de connexion sans charger la page.
/// </summary>
public sealed class LoginWindow : Form
{
    private readonly WebView2 _web = new() { Dock = DockStyle.Fill, DefaultBackgroundColor = Color.FromArgb(5, 6, 7) };
    private readonly TaskCompletionSource<string?> _done = new();
    private readonly CoreWebView2Environment _env;
    private readonly string _url;

    public Task<string?> Result => _done.Task;
    public string? Error { get; private set; }

    public LoginWindow(CoreWebView2Environment env, string authorizeUrl)
    {
        _env = env;
        _url = authorizeUrl;
        Text = "Connexion avec Discord · Parallax Signature";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterParent;
        Size = new Size(560, 820);
        MinimumSize = new Size(420, 600);
        BackColor = Color.FromArgb(5, 6, 7);
        Controls.Add(_web);
        Load += async (_, _) =>
        {
            try
            {
                await _web.EnsureCoreWebView2Async(_env);
                _web.CoreWebView2.Settings.AreDevToolsEnabled = false;
                _web.CoreWebView2.NavigationStarting += OnNavigation;
                _web.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; TrayApp.OpenUrl(e.Uri); };
                _web.CoreWebView2.Navigate(_url);
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                _done.TrySetResult(null);
                Close();
            }
        };
        FormClosed += (_, _) => _done.TrySetResult(null);
    }

    private void OnNavigation(object? sender, CoreWebView2NavigationStartingEventArgs e)
    {
        if (!Uri.TryCreate(e.Uri, UriKind.Absolute, out var uri)) return;
        var host = uri.Host.ToLowerInvariant();
        var isSite = host.EndsWith("parallax-solutions.org") || host.EndsWith("gbsx347.workers.dev");
        if (!isSite) return;

        // Retour vers le site : on récupère le code, sans afficher la page
        e.Cancel = true;
        var query = HttpUtility.ParseQueryString(uri.Query);
        var fragment = HttpUtility.ParseQueryString(uri.Fragment.TrimStart('#'));
        var code = query["code"];
        var error = query["error_description"] ?? query["error"] ?? fragment["error_description"] ?? fragment["error"];
        if (code == null) Error = error != null ? $"Discord a refusé la connexion ({error})." : "La connexion n’a pas abouti.";
        _done.TrySetResult(code);
        BeginInvoke(new Action(Close));
    }
}
