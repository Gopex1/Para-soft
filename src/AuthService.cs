using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ParallaxSignature;

public sealed record Profile(
    string Id, string? Pseudo, string? DiscordUsername, string? AvatarUrl,
    string? Grade, string? Status, string? AccessSource, string? StatusReason, DateTime? LastVerifiedAt)
{
    public string DisplayName => Pseudo ?? DiscordUsername ?? "Membre";
}

/// <summary>
/// Connexion obligatoire avec Discord, comme sur le site : même compte, mêmes
/// règles d'accès (membre actif du serveur Parallax, rôles vérifiés il y a moins de 7 jours).
/// La session est gardée chiffrée par Windows (DPAPI), lisible seulement par ce compte Windows.
/// </summary>
public static class AuthService
{
    public const string SupabaseUrl = "https://dajnfeifardrcztamwjh.supabase.co";
    public const string PublishableKey = "sb_publishable_GMFBDhu_d_BTnTkk4zOL9w_dNGj8yG6";
    // Adresse de retour déjà autorisée pour le site : le programme l'intercepte avant qu'elle ne se charge
    public const string RedirectUrl = "https://parallax-solutions.gbsx347.workers.dev/auth-callback.html";
    private const int VerifyDays = 7;
    private static readonly Dictionary<string, int> GradeRank = new() { ["membre"] = 1, ["officier"] = 2, ["direction"] = 3 };

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    private static string SessionPath => Path.Combine(Settings.Folder, "session.bin");

    private static string? _accessToken;
    private static string? _refreshToken;
    private static DateTime _expiresAt;
    private static string? _userId;
    private static string? _verifier;

    public static Profile? Profile { get; private set; }
    public static bool SignedIn => Profile != null && AccessState(Profile) == "ok";

    /* -------------------------------------------------------- connexion */
    /// <summary>Adresse de connexion Discord (méthode PKCE : le code ne sert qu'à ce programme).</summary>
    public static string BeginLogin()
    {
        _verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(_verifier)));
        return $"{SupabaseUrl}/auth/v1/authorize?provider=discord" +
               $"&redirect_to={Uri.EscapeDataString(RedirectUrl)}" +
               $"&scopes={Uri.EscapeDataString("identify email guilds.members.read")}" +
               $"&code_challenge={challenge}&code_challenge_method=s256";
    }

    /// <summary>Échange le code contre une session, vérifie les rôles Discord, charge le profil.</summary>
    public static async Task<string> CompleteLoginAsync(string code)
    {
        if (_verifier == null) throw new InvalidOperationException("Connexion non commencée.");
        using var doc = await PostAsync("/auth/v1/token?grant_type=pkce", new { auth_code = code, code_verifier = _verifier }, null);
        _verifier = null;
        ReadSession(doc.RootElement);
        var providerToken = doc.RootElement.TryGetProperty("provider_token", out var pt) ? pt.GetString() : null;
        if (string.IsNullOrEmpty(providerToken)) throw new AuthException("Autorisation Discord manquante. Reconnectez-vous avec Discord.");

        // Même vérification que la page auth-callback du site
        using (var req = Request(HttpMethod.Post, "/functions/v1/discord-verify", _accessToken))
        {
            req.Content = Json(new { provider_token = providerToken });
            using var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode)
            {
                var code2 = "";
                try { using var err = JsonDocument.Parse(await res.Content.ReadAsStringAsync()); code2 = err.RootElement.GetProperty("error").GetString() ?? ""; }
                catch { /* réponse illisible */ }
                throw new AuthException(code2 switch
                {
                    "discord_token_invalid" => "Discord n’a pas confirmé votre identité. Reconnectez-vous.",
                    "discord_mismatch" => "Le compte Discord ne correspond pas à votre session. Reconnectez-vous.",
                    "discord_unavailable" => "Discord ne répond pas pour le moment. Réessayez dans quelques minutes.",
                    _ => "La vérification de vos rôles Discord a échoué. Réessayez."
                });
            }
        }
        await LoadProfileAsync();
        SaveSession();
        return AccessState(Profile);
    }

    /// <summary>Au lancement : reprend la session enregistrée, si elle est encore valable.</summary>
    public static async Task<string> RestoreAsync()
    {
        _refreshToken = LoadStoredRefreshToken();
        if (_refreshToken == null) return "signed_out";
        try
        {
            await RefreshAsync();
            await LoadProfileAsync();
            SaveSession();
            return AccessState(Profile);
        }
        catch (HttpRequestException)
        {
            return "offline";
        }
        catch
        {
            SignOutLocal();
            return "signed_out";
        }
    }

    /// <summary>Vérifie à nouveau l'accès (toutes les quelques heures).</summary>
    public static async Task<string> RecheckAsync()
    {
        if (_refreshToken == null) return "signed_out";
        await EnsureTokenAsync();
        await LoadProfileAsync();
        SaveSession();
        return AccessState(Profile);
    }

    public static async Task SignOutAsync()
    {
        try
        {
            if (_accessToken != null)
            {
                using var req = Request(HttpMethod.Post, "/auth/v1/logout", _accessToken);
                using var _ = await Http.SendAsync(req);
            }
        }
        catch { /* hors ligne : on oublie la session quand même */ }
        SignOutLocal();
    }

    private static void SignOutLocal()
    {
        _accessToken = _refreshToken = _userId = null;
        Profile = null;
        try { if (File.Exists(SessionPath)) File.Delete(SessionPath); } catch { /* sans importance */ }
    }

    /* -------------------------------------------------- règles d'accès */
    /// <summary>Mêmes règles que le site (fonction accessState / has_access).</summary>
    public static string AccessState(Profile? p)
    {
        if (p == null) return "missing";
        switch (p.Status)
        {
            case "pending": return "pending";
            case "refused": return "refused";
            case "revoked": return "revoked";
            case "active": break;
            default: return "pending";
        }
        if (p.AccessSource != "manual" && (p.LastVerifiedAt == null || DateTime.UtcNow - p.LastVerifiedAt.Value > TimeSpan.FromDays(VerifyDays)))
            return "expired";
        if (!GradeRank.TryGetValue(p.Grade ?? "", out var rank) || rank < 1) return "forbidden";
        return "ok";
    }

    public static string AccessMessage(string state, Profile? p) => state switch
    {
        "ok" => "",
        "pending" => "Votre compte attend la validation d’un officier.",
        "refused" => p?.StatusReason == "not_in_guild"
            ? "Vous n’êtes pas sur le serveur Discord Parallax Solutions."
            : "Votre compte Discord n’a pas de rôle Parallax Solutions.",
        "revoked" => "Votre accès a été retiré par un officier.",
        "expired" => "Vos rôles Discord doivent être revérifiés : reconnectez-vous.",
        "forbidden" => "Accès réservé aux membres.",
        "offline" => "Pas de connexion au site pour le moment.",
        _ => "Connectez-vous avec Discord pour utiliser le programme."
    };

    /* ------------------------------------------------------- utilitaires */
    public static async Task<string> EnsureTokenAsync()
    {
        if (_accessToken == null || DateTime.UtcNow > _expiresAt.AddSeconds(-90)) await RefreshAsync();
        return _accessToken ?? throw new AuthException("Session expirée.");
    }

    private static async Task RefreshAsync()
    {
        if (_refreshToken == null) throw new AuthException("Session expirée.");
        using var doc = await PostAsync("/auth/v1/token?grant_type=refresh_token", new { refresh_token = _refreshToken }, null);
        ReadSession(doc.RootElement);
        SaveSession(); // le jeton de renouvellement change à chaque fois
    }

    private static void ReadSession(JsonElement s)
    {
        _accessToken = s.GetProperty("access_token").GetString();
        _refreshToken = s.GetProperty("refresh_token").GetString();
        var expiresIn = s.TryGetProperty("expires_in", out var e) ? e.GetInt32() : 3600;
        _expiresAt = DateTime.UtcNow.AddSeconds(expiresIn);
        if (s.TryGetProperty("user", out var u) && u.TryGetProperty("id", out var id)) _userId = id.GetString();
    }

    private static async Task LoadProfileAsync()
    {
        var token = await EnsureTokenAsync();
        var cols = "id,pseudo,discord_username,avatar_url,grade,status,access_source,status_reason,last_verified_at";
        using var req = Request(HttpMethod.Get, $"/rest/v1/profiles?id=eq.{Uri.EscapeDataString(_userId ?? "")}&select={cols}", token);
        using var res = await Http.SendAsync(req);
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var rows = doc.RootElement;
        if (rows.GetArrayLength() == 0) { Profile = null; return; }
        var r = rows[0];
        string? S(string n) => r.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        DateTime? lastVerified = DateTime.TryParse(S("last_verified_at"), null, System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
        Profile = new Profile(S("id") ?? "", S("pseudo"), S("discord_username"), S("avatar_url"), S("grade"), S("status"), S("access_source"), S("status_reason"), lastVerified);
    }

    private static HttpRequestMessage Request(HttpMethod method, string path, string? token)
    {
        var req = new HttpRequestMessage(method, SupabaseUrl + path);
        req.Headers.Add("apikey", PublishableKey);
        if (token != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return req;
    }

    private static StringContent Json(object body) => new(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");

    private static async Task<JsonDocument> PostAsync(string path, object body, string? token)
    {
        using var req = Request(HttpMethod.Post, path, token);
        req.Content = Json(body);
        using var res = await Http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode) throw new AuthException("La connexion a échoué. Réessayez.");
        return JsonDocument.Parse(text);
    }

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /* ------------------------------------- session chiffrée par Windows */
    private static void SaveSession()
    {
        if (_refreshToken == null) return;
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(_refreshToken), null, DataProtectionScope.CurrentUser);
            File.WriteAllBytes(SessionPath, data);
        }
        catch { /* la session ne sera pas reprise au prochain lancement */ }
    }

    private static string? LoadStoredRefreshToken()
    {
        try
        {
            if (!File.Exists(SessionPath)) return null;
            var data = ProtectedData.Unprotect(File.ReadAllBytes(SessionPath), null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(data);
        }
        catch
        {
            return null;
        }
    }
}

public sealed class AuthException : Exception
{
    public AuthException(string message) : base(message) { }
}
