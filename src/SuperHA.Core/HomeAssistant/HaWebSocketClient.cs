using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SuperHA.Core.HomeAssistant;

/// <summary>
/// Thin client for the Home Assistant WebSocket API (https://developers.home-assistant.io/docs/api/websocket).
/// One instance is one authenticated connection; when it drops, <see cref="Closed"/> fires and the owner
/// makes a new one (see <see cref="HaConnection"/>).
/// </summary>
public sealed class HaWebSocketClient : IAsyncDisposable
{
    private readonly ClientWebSocket _ws = new();
    private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonElement>> _pending = new();
    private readonly ConcurrentDictionary<int, Action<JsonElement>> _subscriptions = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly CancellationTokenSource _life = new();
    private int _nextId;

    /// <summary>Raised once, from the receive loop, when the connection ends. Null means a clean close.</summary>
    public event Action<Exception?>? Closed;

    public string? HaVersion { get; private set; }

    private HaWebSocketClient() => _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(30);

    /// <summary>Turns <c>http://host:8123</c> into <c>ws://host:8123/api/websocket</c> (https → wss).</summary>
    public static Uri WebSocketUri(Uri baseUrl)
    {
        if (baseUrl.Scheme is "ws" or "wss") return baseUrl;
        var builder = new UriBuilder(baseUrl) { Scheme = baseUrl.Scheme == "https" ? "wss" : "ws" };
        builder.Path = builder.Path.TrimEnd('/') + "/api/websocket";
        return builder.Uri;
    }

    public static async Task<HaWebSocketClient> ConnectAsync(Uri webSocketUri, string token, CancellationToken ct = default)
    {
        var client = new HaWebSocketClient();
        try
        {
            await client._ws.ConnectAsync(webSocketUri, ct).ConfigureAwait(false);

            var hello = await client.ReceiveAsync(ct).ConfigureAwait(false);
            if (Type(hello) != "auth_required") throw new HaProtocolException($"Expected auth_required, got {Type(hello)}.");

            await client.SendAsync(new JsonObject { ["type"] = "auth", ["access_token"] = token }, ct).ConfigureAwait(false);
            var auth = await client.ReceiveAsync(ct).ConfigureAwait(false);
            switch (Type(auth))
            {
                case "auth_ok":
                    client.HaVersion = auth.TryGetProperty("ha_version", out var v) ? v.GetString() : null;
                    break;
                case "auth_invalid":
                    throw new HaAuthException(auth.TryGetProperty("message", out var m) ? m.GetString() ?? "Invalid token." : "Invalid token.");
                default:
                    throw new HaProtocolException($"Unexpected auth reply {Type(auth)}.");
            }

            _ = client.ReceiveLoopAsync();
            return client;
        }
        catch
        {
            await client.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    /// <summary>Sends a command (the <c>id</c> is added here) and returns its <c>result</c>.</summary>
    public async Task<JsonElement> CommandAsync(JsonObject command, CancellationToken ct = default)
    {
        var id = Interlocked.Increment(ref _nextId);
        command["id"] = id;
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        using var reg = ct.Register(() => tcs.TrySetCanceled(ct));
        try
        {
            await SendAsync(command, ct).ConfigureAwait(false);
            return await tcs.Task.ConfigureAwait(false);
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    public Task<JsonElement> CommandAsync(string type, CancellationToken ct = default) =>
        CommandAsync(new JsonObject { ["type"] = type }, ct);

    /// <summary>Subscribes to an event type; <paramref name="onEvent"/> gets the <c>event</c> object, on the receive thread.</summary>
    public async Task SubscribeEventsAsync(string eventType, Action<JsonElement> onEvent, CancellationToken ct = default)
    {
        var id = Interlocked.Increment(ref _nextId);
        _subscriptions[id] = onEvent;
        var command = new JsonObject { ["type"] = "subscribe_events", ["event_type"] = eventType, ["id"] = id };
        var tcs = new TaskCompletionSource<JsonElement>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        try
        {
            await SendAsync(command, ct).ConfigureAwait(false);
            await tcs.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            _subscriptions.TryRemove(id, out _);
            throw;
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    public Task CallServiceAsync(string domain, string service, string entityId, JsonObject? data = null, CancellationToken ct = default)
    {
        var command = new JsonObject
        {
            ["type"] = "call_service",
            ["domain"] = domain,
            ["service"] = service,
            ["target"] = new JsonObject { ["entity_id"] = entityId },
        };
        if (data is not null) command["service_data"] = data.DeepClone();
        return CommandAsync(command, ct);
    }

    private async Task SendAsync(JsonObject message, CancellationToken ct)
    {
        var bytes = Encoding.UTF8.GetBytes(message.ToJsonString());
        await _sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await _ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private async Task<JsonElement> ReceiveAsync(CancellationToken ct)
    {
        var buffer = new byte[16 * 1024];
        using var message = new MemoryStream();
        while (true)
        {
            var result = await _ws.ReceiveAsync(buffer, ct).ConfigureAwait(false);
            if (result.MessageType == WebSocketMessageType.Close)
                throw new WebSocketException(WebSocketError.ConnectionClosedPrematurely, "Home Assistant closed the connection.");
            message.Write(buffer, 0, result.Count);
            if (result.EndOfMessage) break;
        }

        message.Position = 0;
        using var doc = await JsonDocument.ParseAsync(message, cancellationToken: ct).ConfigureAwait(false);
        return doc.RootElement.Clone();
    }

    private async Task ReceiveLoopAsync()
    {
        Exception? error = null;
        try
        {
            while (!_life.IsCancellationRequested)
            {
                var message = await ReceiveAsync(_life.Token).ConfigureAwait(false);
                // HA may coalesce several messages into one JSON array.
                if (message.ValueKind == JsonValueKind.Array)
                    foreach (var m in message.EnumerateArray()) Dispatch(m);
                else
                    Dispatch(message);
            }
        }
        catch (OperationCanceledException) when (_life.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            error = ex;
        }

        foreach (var pending in _pending.Values)
            pending.TrySetException(error ?? new WebSocketException("Connection closed."));
        Closed?.Invoke(error);
    }

    private void Dispatch(JsonElement message)
    {
        if (!message.TryGetProperty("id", out var idElement) || !idElement.TryGetInt32(out var id)) return;

        switch (Type(message))
        {
            case "result" when _pending.TryGetValue(id, out var tcs):
                if (message.TryGetProperty("success", out var ok) && ok.GetBoolean())
                    tcs.TrySetResult(message.TryGetProperty("result", out var r) ? r : default);
                else
                    tcs.TrySetException(HaCommandException.From(message));
                break;
            case "event" when _subscriptions.TryGetValue(id, out var handler) && message.TryGetProperty("event", out var ev):
                handler(ev);
                break;
        }
    }

    private static string? Type(JsonElement message) =>
        message.TryGetProperty("type", out var t) ? t.GetString() : null;

    public async ValueTask DisposeAsync()
    {
        _life.Cancel();
        try
        {
            if (_ws.State == WebSocketState.Open)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                await _ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, timeout.Token).ConfigureAwait(false);
            }
        }
        catch
        {
            // Closing is best effort.
        }
        _ws.Dispose();
        _life.Dispose();
    }
}

public class HaProtocolException(string message) : Exception(message);

public sealed class HaAuthException(string message) : HaProtocolException(message);

public sealed class HaCommandException(string code, string message) : HaProtocolException(message)
{
    public string Code { get; } = code;

    internal static HaCommandException From(JsonElement result)
    {
        var code = "unknown_error";
        var message = "Home Assistant reported an error.";
        if (result.TryGetProperty("error", out var error))
        {
            if (error.TryGetProperty("code", out var c)) code = c.GetString() ?? code;
            if (error.TryGetProperty("message", out var m)) message = m.GetString() ?? message;
        }
        return new HaCommandException(code, message);
    }
}
