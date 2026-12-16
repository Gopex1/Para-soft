using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ParallaxSignature;

public sealed class OreSignature
{
    [JsonPropertyName("resource_name")] public string Name { get; set; } = "";
    [JsonPropertyName("mining_type")] public string Type { get; set; } = "ship";   // ship | vehicle | hand
    [JsonPropertyName("signature")] public int Signature { get; set; }
    [JsonPropertyName("systems")] public string[]? Systems { get; set; }
    [JsonPropertyName("game_version")] public string? GameVersion { get; set; }
}

/// <summary>
/// Signatures des minerais : téléchargées depuis la base du site (mises à jour
/// automatiquement après les patches), gardées en cache, avec une copie intégrée
/// au programme pour le tout premier lancement sans Internet.
/// </summary>
public static class SignatureData
{
    // Adresse et clé PUBLIQUE du site (la même que dans le navigateur) : lecture seule.
    private const string SupabaseUrl = "https://dajnfeifardrcztamwjh.supabase.co";
    private const string PublishableKey = "sb_publishable_GMFBDhu_d_BTnTkk4zOL9w_dNGj8yG6";

    private static string CachePath => Path.Combine(Settings.Folder, "signatures.json");
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static List<OreSignature> Current { get; private set; } = new();
    public static DateTime? UpdatedAt { get; private set; }

    public static void LoadLocal()
    {
        try
        {
            if (File.Exists(CachePath))
            {
                var cached = JsonSerializer.Deserialize<List<OreSignature>>(File.ReadAllText(CachePath));
                if (cached is { Count: > 0 })
                {
                    Current = cached;
                    UpdatedAt = File.GetLastWriteTime(CachePath);
                    return;
                }
            }
        }
        catch { /* cache abîmé : copie intégrée */ }

        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("signatures.json");
        if (stream != null) Current = JsonSerializer.Deserialize<List<OreSignature>>(stream) ?? new();
    }

    /// <summary>Télécharge les signatures à jour. Renvoie false si le site est injoignable.</summary>
    public static async Task<bool> RefreshAsync()
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{SupabaseUrl}/rest/v1/rpc/mining_signatures");
            req.Headers.Add("apikey", PublishableKey);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            req.Content = new StringContent("{}", Encoding.UTF8, "application/json");
            using var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode) return false;
            var json = await res.Content.ReadAsStringAsync();
            var list = JsonSerializer.Deserialize<List<OreSignature>>(json);
            if (list is not { Count: > 0 }) return false;
            Current = list;
            UpdatedAt = DateTime.Now;
            Directory.CreateDirectory(Settings.Folder);
            await File.WriteAllTextAsync(CachePath, json);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static string? GameVersion => Current.Select(o => o.GameVersion).FirstOrDefault(v => !string.IsNullOrEmpty(v));
}
