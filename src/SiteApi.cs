using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace ParallaxSignature;

/// <summary>Appels au site (base Supabase) avec la session du membre connecté.</summary>
public static class SiteApi
{
    // Réponses compressées (gzip/brotli) : 5 à 10 fois moins de données reçues du site
    private static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(20) };

    private static async Task<HttpRequestMessage> RequestAsync(HttpMethod method, string path)
    {
        var token = await AuthService.EnsureTokenAsync();
        var req = new HttpRequestMessage(method, AuthService.SupabaseUrl + path);
        req.Headers.Add("apikey", AuthService.PublishableKey);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return req;
    }

    /// <summary>Appelle une fonction de la base (RPC) et renvoie sa réponse JSON.</summary>
    public static async Task<JsonDocument> RpcAsync(string name, object args)
    {
        using var req = await RequestAsync(HttpMethod.Post, $"/rest/v1/rpc/{name}");
        req.Content = new StringContent(JsonSerializer.Serialize(args), Encoding.UTF8, "application/json");
        using var res = await Http.SendAsync(req);
        var text = await res.Content.ReadAsStringAsync();
        if (!res.IsSuccessStatusCode)
        {
            var message = "Le site a refusé l’opération.";
            try
            {
                using var err = JsonDocument.Parse(text);
                if (err.RootElement.TryGetProperty("message", out var m) && m.GetString() is { Length: > 0 } msg) message = msg;
            }
            catch { /* réponse illisible */ }
            throw new SiteException(message);
        }
        return JsonDocument.Parse(string.IsNullOrWhiteSpace(text) ? "null" : text);
    }

    /// <summary>Ajoute ou met à jour des lignes (droits du membre), clé de conflit donnée.</summary>
    public static async Task UpsertAsync(string table, string onConflict, IEnumerable<System.Text.Json.Nodes.JsonObject> rows)
    {
        using var req = await RequestAsync(HttpMethod.Post, $"/rest/v1/{table}?on_conflict={Uri.EscapeDataString(onConflict)}");
        req.Headers.Add("Prefer", "resolution=merge-duplicates,return=minimal");
        req.Content = new StringContent(new System.Text.Json.Nodes.JsonArray(rows.Select(r => (System.Text.Json.Nodes.JsonNode?)r.DeepClone()).ToArray()).ToJsonString(), Encoding.UTF8, "application/json");
        using var res = await Http.SendAsync(req);
        if (!res.IsSuccessStatusCode)
        {
            var text = await res.Content.ReadAsStringAsync();
            var message = "Le site a refusé l’enregistrement.";
            try
            {
                using var err = JsonDocument.Parse(text);
                if (err.RootElement.TryGetProperty("message", out var m) && m.GetString() is { Length: > 0 } msg) message = msg;
            }
            catch { /* réponse illisible */ }
            throw new SiteException(message);
        }
    }

    /// <summary>Lecture d'une table (droits du membre).</summary>
    public static async Task<JsonDocument> GetAsync(string pathAndQuery)
    {
        using var req = await RequestAsync(HttpMethod.Get, "/rest/v1/" + pathAndQuery);
        using var res = await Http.SendAsync(req);
        res.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync());
    }
}

public sealed class SiteException : Exception
{
    public SiteException(string message) : base(message) { }
}
