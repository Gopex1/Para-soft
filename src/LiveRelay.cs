using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ParallaxSignature;

/// <summary>
/// Relais « Corpo en direct » : connexion permanente (WebSocket) au serveur de la corpo.
/// Chaque membre y envoie son état dès qu'il change (jusqu'à une fois par seconde en combat)
/// et reçoit tout de suite celui des autres, sans relire la base du site.
/// Si le relais est injoignable, le programme revient à l'ancienne méthode (base du site).
/// </summary>
public sealed class LiveRelay : IDisposable
{
    public const string Url = "wss://live.parallax-solutions.org/ws";
    // Secours si l'hébergeur bloque les WebSockets : envoi par POST et réception par « long polling »
    public const string HttpBase = "https://live.parallax-solutions.org/api/";
    private static readonly HttpClient Http = new(new HttpClientHandler { AutomaticDecompression = System.Net.DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(40) };
    private bool _httpMode;
    private int _wsFails;
    private long _since = -1;

    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly object _gate = new();
    private readonly Dictionary<string, JsonObject> _rows = new();
    private ClientWebSocket? _ws;
    private Task? _loop;

    /// <summary>Connecté et accepté par le relais.</summary>
    public bool Connected { get; private set; }
    /// <summary>Appelé (hors du fil de l'interface) quand l'état d'un membre change ou que la connexion change.</summary>
    public event Action? Changed;
    /// <summary>Alerte reçue (SOS, marqueur, ordre, message). Hors du fil de l'interface.</summary>
    public event Action<JsonObject>? AlertReceived;
    /// <summary>Envoi d'alerte refusé par le relais (trop rapproché, réservé aux officiers…).</summary>
    public event Action<string>? AlertRefused;
    private readonly HashSet<string> _alertSeen = new();
    /// <summary>Opérations en cours (chrono, phase, journal), par sortie.</summary>
    private readonly Dictionary<string, JsonObject> _ops = new();
    public event Action? OpsChanged;
    public event Action<string>? OpRefused;
    public Dictionary<string, JsonObject> Ops() { lock (_gate) return _ops.ToDictionary(k => k.Key, v => (JsonObject)v.Value.DeepClone()); }

    /// <summary>Chef de la sortie ou officier : lancer, mettre en pause, reprendre, changer de phase, terminer.</summary>
    public async Task<string?> SendOpAsync(string raidId, string action, string? phase, string? call = null, string? answer = null)
    {
        if (!Connected) return "relais_injoignable";
        var body = new Dictionary<string, object?> { ["raid"] = raidId, ["action"] = action, ["phase"] = phase, ["call"] = call, ["answer"] = answer };
        if (!_httpMode) { body["t"] = "op"; return await SendAsync(body) ? null : "envoi_impossible"; }
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, HttpBase + "op") { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", await AuthService.EnsureTokenAsync());
            using var res = await Http.SendAsync(req, _cts.Token);
            if (res.IsSuccessStatusCode) return null;
            try { return JsonNode.Parse(await res.Content.ReadAsStringAsync())?["error"]?.GetValue<string>() ?? "refus"; } catch { return "refus"; }
        }
        catch (Exception ex) { Diagnostic.Log("Relais corpo (opération) : " + ex.Message); return "envoi_impossible"; }
    }

    /// <summary>Partage « raid seulement » d'une sortie (participants qui ne partagent pas leur état à toute la corpo).</summary>
    /// <summary>Mon temps de raid par sortie, tel que le relais le compte.</summary>
    public readonly Dictionary<string, JsonObject> MyRaidTime = new();

    public async Task<List<JsonObject>> GetRaidCrewAsync(string raidId)
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, HttpBase + "raid?id=" + Uri.EscapeDataString(raidId));
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", await AuthService.EnsureTokenAsync());
            using var res = await Http.SendAsync(req, _cts.Token);
            if (!res.IsSuccessStatusCode) return new();
            var doc = JsonNode.Parse(await res.Content.ReadAsStringAsync());
            // Mon temps de raid (jeu lancé ou non pendant l'opération), compté par le relais
            if (doc?["me"] is JsonObject me) MyRaidTime[raidId] = (JsonObject)me.DeepClone(); else MyRaidTime.Remove(raidId);
            return (doc?["rows"] as JsonArray ?? new()).OfType<JsonObject>().Select(x => (JsonObject)x.DeepClone()).ToList();
        }
        catch { return new(); }
    }

    private void OnOps(JsonNode? list, bool replace)
    {
        if (list is not JsonArray arr) return;
        if (arr.Count == 0 && !replace) return;
        lock (_gate)
        {
            if (replace) _ops.Clear();
            foreach (var o in arr.OfType<JsonObject>())
                if (o["raid_id"]?.GetValue<string>() is { } id) _ops[id] = (JsonObject)o.DeepClone();
        }
        try { OpsChanged?.Invoke(); } catch (Exception ex) { Diagnostic.Log("Relais corpo (opérations) : " + ex.Message); }
    }

    public void Start() => _loop ??= Task.Run(RunAsync);

    /// <summary>Copie de l'état reçu de tous les membres.</summary>
    public List<JsonObject> Snapshot()
    {
        lock (_gate) return _rows.Values.Select(r => (JsonObject)r.DeepClone()).ToList();
    }

    /// <summary>Envoie un message au relais (ignoré si la connexion n'est pas prête).</summary>
    public async Task<bool> SendAsync(object message)
    {
        if (_httpMode)
        {
            var json = JsonSerializer.Serialize(message);
            if (json.Contains("\"t\":\"auth\"")) return true; // en HTTP, le jeton part avec chaque requête
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, HttpBase + "p") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", await AuthService.EnsureTokenAsync());
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
                cts.CancelAfter(8000);
                using var res = await Http.SendAsync(req, cts.Token);
                return res.IsSuccessStatusCode;
            }
            catch (Exception ex) { Diagnostic.Log("Relais corpo (envoi HTTP) : " + ex.Message); return false; }
        }
        var ws = _ws;
        if (ws is not { State: WebSocketState.Open }) return false;
        var data = JsonSerializer.SerializeToUtf8Bytes(message);
        if (!await _sendLock.WaitAsync(2000)) return false;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token);
            cts.CancelAfter(5000);
            await ws.SendAsync(data, WebSocketMessageType.Text, true, cts.Token);
            return true;
        }
        catch (Exception ex) { Diagnostic.Log("Relais corpo (envoi) : " + ex.Message); return false; }
        finally { _sendLock.Release(); }
    }

    /// <summary>Envoie une alerte (SOS, marqueur, ordre ou message). Renvoie le motif de refus, ou null.</summary>
    public async Task<string?> SendAlertAsync(object alert)
    {
        if (!Connected) return "relais_injoignable";
        if (!_httpMode) return await SendAsync(new { t = "a", a = alert }) ? null : "envoi_impossible";
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, HttpBase + "a") { Content = new StringContent(JsonSerializer.Serialize(new { a = alert }), Encoding.UTF8, "application/json") };
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", await AuthService.EnsureTokenAsync());
            using var res = await Http.SendAsync(req, _cts.Token);
            if (res.IsSuccessStatusCode) return null;
            try { return JsonNode.Parse(await res.Content.ReadAsStringAsync())?["error"]?.GetValue<string>() ?? "refus"; } catch { return "refus"; }
        }
        catch (Exception ex) { Diagnostic.Log("Relais corpo (alerte) : " + ex.Message); return "envoi_impossible"; }
    }

    /// <summary>Équipage des raids : état partagé seulement pour les sorties où le membre est inscrit.</summary>
    public async Task<bool> SendRaidAsync(Dictionary<string, object?> raid)
    {
        if (!Connected) return false;
        if (!_httpMode) return await SendAsync(new { t = "r", r = raid });
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, HttpBase + "r") { Content = new StringContent(JsonSerializer.Serialize(new { r = raid }), Encoding.UTF8, "application/json") };
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", await AuthService.EnsureTokenAsync());
            using var res = await Http.SendAsync(req, _cts.Token);
            return res.IsSuccessStatusCode;
        }
        catch (Exception ex) { Diagnostic.Log("Relais corpo (raid) : " + ex.Message); return false; }
    }

    /// <summary>history : alertes déjà passées, reçues à la connexion (pas des alertes qui arrivent en direct).</summary>
    private void OnAlerts(JsonNode? list, bool history = false)
    {
        if (list is not JsonArray arr) return;
        foreach (var a in arr.OfType<JsonObject>()) OnAlert(a, history);
    }
    private void OnAlert(JsonObject a, bool history = false)
    {
        var id = a["id"]?.GetValue<string>();
        if (id == null) return;
        lock (_gate) { if (!_alertSeen.Add(id)) return; if (_alertSeen.Count > 500) _alertSeen.Clear(); }
        var copy = (JsonObject)a.DeepClone();
        copy["_history"] = history;
        try { AlertReceived?.Invoke(copy); } catch (Exception ex) { Diagnostic.Log("Relais corpo (alerte reçue) : " + ex.Message); }
    }

    private async Task RunAsync()
    {
        var wait = 2;
        while (!_cts.IsCancellationRequested)
        {
            if (!AuthService.SignedIn) { await Delay(5000); continue; }
            if (_httpMode)
            {
                if (await PollOnceAsync()) wait = 2;
                else { await Delay(wait * 1000); wait = Math.Min(120, wait * 2); }
                continue;
            }
            var accepted = false;
            try
            {
                using var ws = new ClientWebSocket();
                ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);
                ws.Options.DangerousDeflateOptions = new WebSocketDeflateOptions(); // messages compressés
                ws.Options.SetRequestHeader("User-Agent", "ParallaxSignature");
                using (var connect = CancellationTokenSource.CreateLinkedTokenSource(_cts.Token))
                {
                    connect.CancelAfter(15000);
                    await ws.ConnectAsync(new Uri(Url), connect.Token);
                }
                _ws = ws;
                await SendAsync(new { t = "auth", token = await AuthService.EnsureTokenAsync() });
                var buffer = new byte[64 * 1024];
                using var msg = new MemoryStream();
                while (ws.State == WebSocketState.Open && !_cts.IsCancellationRequested)
                {
                    var r = await ws.ReceiveAsync(buffer, _cts.Token);
                    if (r.MessageType == WebSocketMessageType.Close) break;
                    msg.Write(buffer, 0, r.Count);
                    if (msg.Length > 4 * 1024 * 1024) throw new InvalidDataException("message trop long");
                    if (!r.EndOfMessage) continue;
                    var text = Encoding.UTF8.GetString(msg.GetBuffer(), 0, (int)msg.Length);
                    msg.SetLength(0);
                    if (await HandleAsync(text)) { accepted = true; wait = 2; }
                }
                if (ws.CloseStatus is { } cs && (int)cs == 4003) Diagnostic.Log("Relais corpo : accès refusé (" + ws.CloseStatusDescription + ")");
            }
            catch (OperationCanceledException) when (_cts.IsCancellationRequested) { break; }
            catch (Exception ex) { Diagnostic.Log("Relais corpo : " + ex.Message); }
            finally
            {
                _ws = null;
                if (Connected) { Connected = false; lock (_gate) _rows.Clear(); Raise(); }
            }
            // WebSocket refusé deux fois de suite : on passe par HTTP (même relais, même sécurité)
            if (!accepted && ++_wsFails >= 2) { _httpMode = true; _since = -1; Diagnostic.Log("Relais corpo : WebSocket indisponible, passage en mode HTTP"); continue; }
            if (accepted) _wsFails = 0;
            // Reconnexion de plus en plus espacée tant que le relais ne répond pas (2 s → 2 min)
            await Delay(wait * 1000);
            wait = accepted ? 2 : Math.Min(120, wait * 2);
        }
    }

    /// <summary>Mode HTTP : attend les changements (jusqu'à 25 s). Renvoie faux en cas d'échec.</summary>
    private async Task<bool> PollOnceAsync()
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, HttpBase + "poll" + (_since >= 0 ? "?since=" + _since : ""));
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", await AuthService.EnsureTokenAsync());
            using var res = await Http.SendAsync(req, _cts.Token);
            if (!res.IsSuccessStatusCode) throw new HttpRequestException("relais " + (int)res.StatusCode);
            if (JsonNode.Parse(await res.Content.ReadAsStringAsync(_cts.Token)) is not JsonObject m) throw new InvalidDataException("réponse illisible");
            lock (_gate)
            {
                if (m["t"]?.GetValue<string>() == "hello") _rows.Clear();
                if (m["rows"] is JsonArray rows)
                    foreach (var r in rows.OfType<JsonObject>())
                        if (r["profile_id"]?.GetValue<string>() is { } id) _rows[id] = (JsonObject)r.DeepClone();
                if (m["gone"] is JsonArray gone)
                    foreach (var g in gone) if (g?.GetValue<string>() is { } id) _rows.Remove(id);
            }
            _since = m["seq"]?.GetValue<long>() ?? -1;
            Connected = true;
            Raise();
            OnAlerts(m["alerts"], m["t"]?.GetValue<string>() == "hello");
            OnOps(m["ops"], m["t"]?.GetValue<string>() == "hello");
            return true;
        }
        catch (OperationCanceledException) when (_cts.IsCancellationRequested) { return false; }
        catch (Exception ex)
        {
            Diagnostic.Log("Relais corpo (HTTP) : " + ex.Message);
            _since = -1;
            if (Connected) { Connected = false; lock (_gate) _rows.Clear(); Raise(); }
            return false;
        }
    }

    /// <summary>Traite un message du relais. Renvoie vrai quand la connexion vient d'être acceptée.</summary>
    private async Task<bool> HandleAsync(string text)
    {
        JsonObject? m;
        try { m = JsonNode.Parse(text) as JsonObject; } catch { return false; }
        if (m == null) return false;
        switch (m["t"]?.GetValue<string>())
        {
            case "hello":
                lock (_gate)
                {
                    _rows.Clear();
                    if (m["rows"] is JsonArray all)
                        foreach (var r in all.OfType<JsonObject>())
                            if (r["profile_id"]?.GetValue<string>() is { } id) _rows[id] = (JsonObject)r.DeepClone();
                }
                Connected = true;
                Raise();
                OnAlerts(m["alerts"], true);
                OnOps(m["ops"], true);
                return true;
            case "op":
                if (m["o"] is JsonObject op) OnOps(new JsonArray(op.DeepClone()), false);
                break;
            case "op_error":
                try { OpRefused?.Invoke(m["error"]?.GetValue<string>() ?? "refus"); } catch { /* affichage */ }
                break;
            case "alert":
                if (m["a"] is JsonObject al) OnAlert(al);
                break;
            case "alert_error":
                try { AlertRefused?.Invoke(m["error"]?.GetValue<string>() ?? "refus"); } catch { /* affichage */ }
                break;
            case "u":
                if (m["r"] is JsonObject row && row["profile_id"]?.GetValue<string>() is { } uid)
                {
                    lock (_gate) _rows[uid] = (JsonObject)row.DeepClone();
                    Raise();
                }
                break;
            case "d":
                if (m["id"]?.GetValue<string>() is { } gone) { lock (_gate) _rows.Remove(gone); Raise(); }
                break;
            case "reauth":
                await SendAsync(new { t = "auth", token = await AuthService.EnsureTokenAsync() });
                break;
            case "error":
                Diagnostic.Log("Relais corpo : " + m["error"]?.ToString());
                break;
        }
        return false;
    }

    private void Raise()
    {
        try { Changed?.Invoke(); } catch (Exception ex) { Diagnostic.Log("Relais corpo (affichage) : " + ex.Message); }
    }

    private async Task Delay(int ms)
    {
        try { await Task.Delay(ms, _cts.Token); } catch (OperationCanceledException) { /* arrêt */ }
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _ws?.Abort(); } catch { /* déjà fermé */ }
    }
}
