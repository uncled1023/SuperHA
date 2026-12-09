using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SuperHA.Core.Tests;

/// <summary>
/// A tiny stand-in for Home Assistant's WebSocket API: the auth handshake, get_states,
/// subscribe_events, lovelace/config and call_service, enough to exercise the client.
/// </summary>
internal sealed class FakeHomeAssistant : IAsyncDisposable
{
    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<string, int> _subscriptions = new();
    private WebSocket? _socket;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public FakeHomeAssistant()
    {
        var port = FreePort();
        BaseUri = new Uri($"http://localhost:{port}/");
        _listener.Prefixes.Add(BaseUri.ToString());
        _listener.Start();
        _ = AcceptLoopAsync();
    }

    public Uri BaseUri { get; }
    public string Token { get; set; } = "good-token";
    public JsonArray States { get; } = [];
    public Dictionary<string, JsonNode> Dashboards { get; } = new();
    public ConcurrentQueue<JsonObject> Received { get; } = new();

    /// <summary>The result of <c>history/history_during_period</c>.</summary>
    public JsonObject History { get; set; } = new();

    /// <summary>The <c>response</c> returned for <c>weather.get_forecasts</c>.</summary>
    public JsonObject ForecastResponse { get; set; } = new();

    /// <summary>The <c>response</c> returned for <c>calendar.get_events</c>.</summary>
    public JsonObject CalendarResponse { get; set; } = new();

    public Task SubscribedTo(string eventType) => WaitUntil(() => _subscriptions.ContainsKey(eventType));

    public async Task SendEventAsync(string eventType, JsonObject data)
    {
        await SubscribedTo(eventType);
        await SendAsync(new JsonObject
        {
            ["id"] = _subscriptions[eventType],
            ["type"] = "event",
            ["event"] = new JsonObject { ["event_type"] = eventType, ["data"] = data },
        });
    }

    public static async Task WaitUntil(Func<bool> condition, int timeoutMs = 5000)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!condition())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException("Condition not met in time.");
            await Task.Delay(20);
        }
    }

    private async Task AcceptLoopAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext http;
            try { http = await _listener.GetContextAsync(); }
            catch { return; }
            if (!http.Request.IsWebSocketRequest)
            {
                http.Response.StatusCode = 400;
                http.Response.Close();
                continue;
            }
            var ws = await http.AcceptWebSocketAsync(null);
            _socket = ws.WebSocket;
            _ = SessionAsync(ws.WebSocket);
        }
    }

    private async Task SessionAsync(WebSocket ws)
    {
        try
        {
            await SendAsync(new JsonObject { ["type"] = "auth_required", ["ha_version"] = "2026.12.0" });
            var auth = await ReceiveAsync(ws);
            if (auth?["access_token"]?.GetValue<string>() != Token)
            {
                await SendAsync(new JsonObject { ["type"] = "auth_invalid", ["message"] = "Invalid access token or password" });
                ws.Abort(); // HA drops the connection after auth_invalid
                return;
            }
            await SendAsync(new JsonObject { ["type"] = "auth_ok", ["ha_version"] = "2026.12.0" });

            while (ws.State == WebSocketState.Open && await ReceiveAsync(ws) is { } command)
            {
                Received.Enqueue(command);
                var id = command["id"]!.GetValue<int>();
                switch (command["type"]?.GetValue<string>())
                {
                    case "subscribe_events":
                        _subscriptions[command["event_type"]!.GetValue<string>()] = id;
                        await Result(id, null);
                        break;
                    case "get_states":
                        await Result(id, States.DeepClone());
                        break;
                    case "lovelace/config":
                        var key = command["url_path"]?.GetValue<string>() ?? "";
                        if (Dashboards.TryGetValue(key, out var config)) await Result(id, config.DeepClone());
                        else await Error(id, "config_not_found", "No config found.");
                        break;
                    case "call_service" when command["domain"]?.GetValue<string>() == "calendar":
                        await Result(id, new JsonObject { ["context"] = new JsonObject(), ["response"] = CalendarResponse.DeepClone() });
                        break;
                    case "history/history_during_period":
                        await Result(id, History.DeepClone());
                        break;
                    case "call_service" when command["domain"]?.GetValue<string>() == "weather":
                        await Result(id, new JsonObject { ["context"] = new JsonObject(), ["response"] = ForecastResponse.DeepClone() });
                        break;
                    case "lovelace/dashboards/list":
                        await Result(id, new JsonArray(Dashboards.Keys.Where(k => k != "").Select(k =>
                            (JsonNode)new JsonObject { ["url_path"] = k, ["title"] = k.ToUpperInvariant(), ["mode"] = "storage" }).ToArray()));
                        break;
                    default:
                        await Result(id, null);
                        break;
                }
            }
        }
        catch (WebSocketException)
        {
        }
    }

    private Task Result(int id, JsonNode? result) =>
        SendAsync(new JsonObject { ["id"] = id, ["type"] = "result", ["success"] = true, ["result"] = result });

    private Task Error(int id, string code, string message) =>
        SendAsync(new JsonObject
        {
            ["id"] = id, ["type"] = "result", ["success"] = false,
            ["error"] = new JsonObject { ["code"] = code, ["message"] = message },
        });

    private async Task SendAsync(JsonObject message)
    {
        await WaitUntil(() => _socket is not null);
        await _sendLock.WaitAsync();
        try
        {
            await _socket!.SendAsync(Encoding.UTF8.GetBytes(message.ToJsonString()), WebSocketMessageType.Text, true, CancellationToken.None);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private static async Task<JsonObject?> ReceiveAsync(WebSocket ws)
    {
        var buffer = new byte[64 * 1024];
        using var ms = new MemoryStream();
        while (true)
        {
            var r = await ws.ReceiveAsync(buffer, CancellationToken.None);
            if (r.MessageType == WebSocketMessageType.Close) return null;
            ms.Write(buffer, 0, r.Count);
            if (r.EndOfMessage) break;
        }
        return JsonNode.Parse(ms.ToArray())?.AsObject();
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    public static JsonObject State(string id, string state, JsonObject? attributes = null) => new()
    {
        ["entity_id"] = id,
        ["state"] = state,
        ["attributes"] = attributes ?? new JsonObject(),
        ["last_changed"] = "2026-12-08T10:00:00+00:00",
        ["last_updated"] = "2026-12-08T10:00:00+00:00",
    };

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _socket?.Abort();
        _listener.Close();
        await Task.CompletedTask;
    }
}
