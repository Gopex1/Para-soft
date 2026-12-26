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

    public void Start() => _loop ??= Task.Run(RunAsync);

    /// <summary>Copie de l'état reçu de tous les membres.</summary>
    public List<JsonObject> Snapshot()
    {
        lock (_gate) return _rows.Values.Select(r => (JsonObject)r.DeepClone()).ToList();
    }

    /// <summary>Envoie un message au relais (ignoré si la connexion n'est pas prête).</summary>
    public async Task<bool> SendAsync(object message)
    {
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

    private async Task RunAsync()
    {
        var wait = 2;
        while (!_cts.IsCancellationRequested)
        {
            if (!AuthService.SignedIn) { await Delay(5000); continue; }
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
            // Reconnexion de plus en plus espacée tant que le relais ne répond pas (2 s → 2 min)
            await Delay(wait * 1000);
            wait = accepted ? 2 : Math.Min(120, wait * 2);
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
                return true;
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
