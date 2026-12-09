using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SuperHA.Core.HomeAssistant;

/// <summary>
/// A live, self-healing link to Home Assistant: connects, loads all states, follows
/// <c>state_changed</c> and <c>lovelace_updated</c>, and reconnects with backoff when the link drops.
/// </summary>
public sealed class HaConnection : IDashboardSource
{
    private readonly Uri _webSocketUri;
    private readonly string _token;
    private readonly ConcurrentDictionary<string, JsonElement> _configCache = new();
    private readonly CancellationTokenSource _life = new();
    private HaWebSocketClient? _client;
    private TaskCompletionSource _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public HaConnection(Uri webSocketUri, string token)
    {
        _webSocketUri = webSocketUri;
        _token = token;
    }

    /// <summary>For the add-on: the Supervisor proxies Core's WebSocket API and hands us a token.</summary>
    public static HaConnection ForSupervisor(string supervisorToken) =>
        new(new Uri("ws://supervisor/core/websocket"), supervisorToken);

    public StateStore States { get; } = new();

    public ConnectionStatus Status { get; private set; } = ConnectionStatus.Starting;

    public event Action<string?>? DashboardChanged;
    public event Action? StatusChanged;

    public Task StartAsync(CancellationToken ct = default)
    {
        _ = RunAsync();
        return Task.CompletedTask;
    }

    /// <summary>Waits until connected (or throws once <paramref name="timeout"/> passes).</summary>
    public Task WaitConnectedAsync(TimeSpan timeout, CancellationToken ct = default) =>
        _connected.Task.WaitAsync(timeout, ct);

    private async Task RunAsync()
    {
        var delay = TimeSpan.FromSeconds(2);
        while (!_life.IsCancellationRequested)
        {
            var closed = new TaskCompletionSource<Exception?>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                var client = await HaWebSocketClient.ConnectAsync(_webSocketUri, _token, _life.Token).ConfigureAwait(false);
                client.Closed += ex => closed.TrySetResult(ex);
                _client = client;

                await client.SubscribeEventsAsync("state_changed", OnStateChanged, _life.Token).ConfigureAwait(false);
                await client.SubscribeEventsAsync("lovelace_updated", OnLovelaceUpdated, _life.Token).ConfigureAwait(false);
                var states = await client.CommandAsync("get_states", _life.Token).ConfigureAwait(false);
                States.ReplaceAll(states.Deserialize(HaJsonContext.Default.ListEntityState) ?? []);
                _configCache.Clear();

                SetStatus(new ConnectionStatus(true, $"Connected to Home Assistant {client.HaVersion}"));
                _connected.TrySetResult();
                delay = TimeSpan.FromSeconds(2);

                var error = await closed.Task.WaitAsync(_life.Token).ConfigureAwait(false);
                SetStatus(new ConnectionStatus(false, $"Connection lost{(error is null ? "" : $": {error.Message}")}"));
            }
            catch (OperationCanceledException) when (_life.IsCancellationRequested)
            {
                return;
            }
            catch (HaAuthException ex)
            {
                SetStatus(new ConnectionStatus(false, $"Home Assistant rejected the token: {ex.Message}"));
                delay = TimeSpan.FromMinutes(1); // retrying a bad token quickly gets the IP banned
            }
            catch (Exception ex)
            {
                SetStatus(new ConnectionStatus(false, $"Can't reach Home Assistant: {ex.Message}"));
            }
            finally
            {
                if (_client is { } c) await c.DisposeAsync().ConfigureAwait(false);
                _client = null;
            }

            if (_connected.Task.IsCompleted) _connected = new(TaskCreationOptions.RunContinuationsAsynchronously);
            try { await Task.Delay(delay, _life.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }
            delay = TimeSpan.FromSeconds(Math.Min(60, delay.TotalSeconds * 2));
        }
    }

    private void OnStateChanged(JsonElement ev)
    {
        if (!ev.TryGetProperty("data", out var data)) return;
        if (data.TryGetProperty("new_state", out var newState) && EntityState.FromJson(newState) is { } state)
            States.Set(state);
        else if (data.TryGetProperty("entity_id", out var id) && id.GetString() is { } entityId)
            States.Remove(entityId);
    }

    private void OnLovelaceUpdated(JsonElement ev)
    {
        string? urlPath = null;
        if (ev.TryGetProperty("data", out var data) && data.TryGetProperty("url_path", out var p) && p.ValueKind == JsonValueKind.String)
            urlPath = p.GetString();
        _configCache.TryRemove(CacheKey(urlPath), out _);
        DashboardChanged?.Invoke(urlPath);
    }

    public async Task<IReadOnlyList<DashboardInfo>> GetDashboardsAsync(CancellationToken ct = default)
    {
        var client = RequireClient();
        var list = new List<DashboardInfo> { new(null, "Overview (default)") };
        var result = await client.CommandAsync("lovelace/dashboards/list", ct).ConfigureAwait(false);
        foreach (var d in result.EnumerateArray())
        {
            var mode = d.TryGetProperty("mode", out var m) ? m.GetString() : null;
            if (mode is not ("storage" or "yaml")) continue;
            var urlPath = d.GetProperty("url_path").GetString();
            var title = d.TryGetProperty("title", out var t) ? t.GetString() : null;
            list.Add(new DashboardInfo(urlPath, title ?? urlPath ?? "Dashboard"));
        }
        return list;
    }

    public async Task<JsonElement> GetDashboardConfigAsync(string? urlPath, CancellationToken ct = default)
    {
        if (_configCache.TryGetValue(CacheKey(urlPath), out var cached)) return cached;

        var command = new JsonObject { ["type"] = "lovelace/config", ["force"] = false };
        if (urlPath is not null) command["url_path"] = urlPath;
        try
        {
            var config = await RequireClient().CommandAsync(command, ct).ConfigureAwait(false);
            _configCache[CacheKey(urlPath)] = config;
            return config;
        }
        catch (HaCommandException ex) when (ex.Code == "config_not_found")
        {
            throw new DashboardNotFoundException(urlPath);
        }
    }

    public Task CallServiceAsync(string domain, string service, string entityId, JsonObject? data = null, CancellationToken ct = default) =>
        RequireClient().CallServiceAsync(domain, service, entityId, data, ct);

    public async Task<IReadOnlyList<CalendarEvent>> GetCalendarEventsAsync(IReadOnlyCollection<string> calendars,
        DateTimeOffset start, DateTimeOffset end, CancellationToken ct = default)
    {
        if (calendars.Count == 0) return [];
        var result = await RequireClient().CommandAsync(new JsonObject
        {
            ["type"] = "call_service",
            ["domain"] = "calendar",
            ["service"] = "get_events",
            ["target"] = new JsonObject { ["entity_id"] = new JsonArray(calendars.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()) },
            ["service_data"] = new JsonObject
            {
                ["start_date_time"] = start.ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture),
                ["end_date_time"] = end.ToString("yyyy-MM-ddTHH:mm:sszzz", System.Globalization.CultureInfo.InvariantCulture),
            },
            ["return_response"] = true,
        }, ct).ConfigureAwait(false);
        return result.TryGetProperty("response", out var response) ? CalendarEvent.ParseResponse(response) : [];
    }

    public async Task<IReadOnlyDictionary<string, List<HistoryPoint>>> GetHistoryAsync(IReadOnlyCollection<string> entityIds,
        DateTimeOffset start, DateTimeOffset end, bool withAttributes = false, CancellationToken ct = default)
    {
        if (entityIds.Count == 0) return new Dictionary<string, List<HistoryPoint>>();
        var result = await RequireClient().CommandAsync(new JsonObject
        {
            ["type"] = "history/history_during_period",
            ["start_time"] = start.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            ["end_time"] = end.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            ["entity_ids"] = new JsonArray(entityIds.Select(id => (JsonNode)JsonValue.Create(id)!).ToArray()),
            // minimal_response drops attributes from all but the first and last point, so it's off when they're wanted.
            ["minimal_response"] = !withAttributes,
            ["no_attributes"] = !withAttributes,
            ["significant_changes_only"] = false,
        }, ct).ConfigureAwait(false);
        return HistoryPoint.ParseHistory(result);
    }

    public async Task<IReadOnlyList<ForecastItem>> GetForecastAsync(string weatherEntity, string type, CancellationToken ct = default)
    {
        var result = await RequireClient().CommandAsync(new JsonObject
        {
            ["type"] = "call_service",
            ["domain"] = "weather",
            ["service"] = "get_forecasts",
            ["target"] = new JsonObject { ["entity_id"] = weatherEntity },
            ["service_data"] = new JsonObject { ["type"] = type },
            ["return_response"] = true,
        }, ct).ConfigureAwait(false);
        return result.TryGetProperty("response", out var response) ? ForecastItem.ParseResponse(response, weatherEntity) : [];
    }

    public async Task<JsonElement> GetEnergyPrefsAsync(CancellationToken ct = default) =>
        await RequireClient().CommandAsync("energy/get_prefs", ct).ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<string, List<StatisticChange>>> GetStatisticsAsync(IReadOnlyCollection<string> statisticIds,
        DateTimeOffset start, DateTimeOffset end, string period, CancellationToken ct = default)
    {
        if (statisticIds.Count == 0) return new Dictionary<string, List<StatisticChange>>();
        var result = await RequireClient().CommandAsync(new JsonObject
        {
            ["type"] = "recorder/statistics_during_period",
            ["start_time"] = start.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            ["end_time"] = end.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            ["statistic_ids"] = new JsonArray(statisticIds.Select(id => (JsonNode)JsonValue.Create(id)!).ToArray()),
            ["period"] = period,
            ["types"] = new JsonArray("change"),
            ["units"] = new JsonObject { ["energy"] = "kWh" },
        }, ct).ConfigureAwait(false);
        return StatisticChange.Parse(result);
    }

    private static string Iso(DateTimeOffset t) => t.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture);

    private static JsonArray Strings(IEnumerable<string> values) => new(values.Select(v => (JsonNode)JsonValue.Create(v)!).ToArray());

    public async Task<JsonElement> GetEnergyInfoAsync(CancellationToken ct = default) =>
        await RequireClient().CommandAsync("energy/info", ct).ConfigureAwait(false);

    public async Task<string?> GetCurrencyAsync(CancellationToken ct = default) =>
        Json.Text(await RequireClient().CommandAsync("get_config", ct).ConfigureAwait(false), "currency");

    public async Task<string?> GetCo2SignalEntityAsync(CancellationToken ct = default)
    {
        var registry = await RequireClient().CommandAsync("config/entity_registry/list_for_display", ct).ConfigureAwait(false);
        if (!registry.TryGetProperty("entities", out var entities) || entities.ValueKind != JsonValueKind.Array) return null;
        // The integration has two sensors, carbon intensity (gCO2eq/kWh) and fossil fuel percentage (%): the energy cards use the second.
        return entities.EnumerateArray()
            .Where(e => Json.Text(e, "pl") == "co2signal")
            .Select(e => Json.Text(e, "ei"))
            .OfType<string>()
            .FirstOrDefault(id => States.Get(id)?.Unit == "%");
    }

    public async Task<IReadOnlyDictionary<DateTimeOffset, double>> GetFossilEnergyAsync(IReadOnlyCollection<string> energyStatisticIds,
        string co2StatisticId, DateTimeOffset start, DateTimeOffset end, string period, CancellationToken ct = default)
    {
        var result = await RequireClient().CommandAsync(new JsonObject
        {
            ["type"] = "energy/fossil_energy_consumption",
            ["start_time"] = Iso(start),
            ["end_time"] = Iso(end),
            ["energy_statistic_ids"] = Strings(energyStatisticIds),
            ["co2_statistic_id"] = co2StatisticId,
            ["period"] = period,
        }, ct).ConfigureAwait(false);
        var map = new Dictionary<DateTimeOffset, double>();
        if (result.ValueKind == JsonValueKind.Object)
            foreach (var p in result.EnumerateObject())
                if (p.Value.ValueKind == JsonValueKind.Number
                    && DateTimeOffset.TryParse(p.Name, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t))
                    map[t] = p.Value.GetDouble();
        return map;
    }

    public async Task<JsonElement> GetSolarForecastAsync(CancellationToken ct = default) =>
        await RequireClient().CommandAsync("energy/solar_forecast", ct).ConfigureAwait(false);

    public async Task<IReadOnlyDictionary<string, List<StatisticRow>>> GetStatisticRowsAsync(IReadOnlyCollection<string> statisticIds,
        DateTimeOffset start, DateTimeOffset end, string period, IReadOnlyCollection<string> types, CancellationToken ct = default)
    {
        if (statisticIds.Count == 0) return new Dictionary<string, List<StatisticRow>>();
        var result = await RequireClient().CommandAsync(new JsonObject
        {
            ["type"] = "recorder/statistics_during_period",
            ["start_time"] = Iso(start),
            ["end_time"] = Iso(end),
            ["statistic_ids"] = Strings(statisticIds),
            ["period"] = period,
            ["types"] = Strings(types),
        }, ct).ConfigureAwait(false);
        return StatisticRow.Parse(result);
    }

    public async Task<StatisticValue?> GetStatisticValueAsync(string statisticId, JsonObject period, string type, CancellationToken ct = default)
    {
        var command = new JsonObject
        {
            ["type"] = "recorder/statistic_during_period",
            ["statistic_id"] = statisticId,
            ["types"] = new JsonArray(type),
        };
        foreach (var (key, value) in period) command[key] = value?.DeepClone();
        return StatisticValue.Parse(await RequireClient().CommandAsync(command, ct).ConfigureAwait(false));
    }

    public async Task<IReadOnlyList<TodoItem>> GetTodoItemsAsync(string todoEntity, CancellationToken ct = default) =>
        TodoItem.ParseList(await RequireClient().CommandAsync(new JsonObject { ["type"] = "todo/item/list", ["entity_id"] = todoEntity }, ct)
            .ConfigureAwait(false));

    public async Task<IReadOnlyList<LogbookEntry>> GetLogbookAsync(IReadOnlyCollection<string> entityIds, DateTimeOffset start, DateTimeOffset end,
        CancellationToken ct = default)
    {
        if (entityIds.Count == 0) return [];
        return LogbookEntry.Parse(await RequireClient().CommandAsync(new JsonObject
        {
            ["type"] = "logbook/get_events",
            ["start_time"] = Iso(start),
            ["end_time"] = Iso(end),
            ["entity_ids"] = Strings(entityIds),
        }, ct).ConfigureAwait(false));
    }

    public async Task<AreaRegistry> GetAreasAsync(CancellationToken ct = default)
    {
        var client = RequireClient();
        var areas = await client.CommandAsync("config/area_registry/list", ct).ConfigureAwait(false);
        var entities = await client.CommandAsync("config/entity_registry/list_for_display", ct).ConfigureAwait(false);
        var devices = await client.CommandAsync("config/device_registry/list", ct).ConfigureAwait(false);
        return AreaRegistry.Parse(areas, entities, devices);
    }

    public async Task<byte[]?> GetImageAsync(string url, CancellationToken ct = default)
    {
        var http = _http ??= new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        Uri uri;
        var withToken = false;
        if (url.StartsWith("/api/", StringComparison.Ordinal))
        {
            uri = ApiUri(url["/api/".Length..]);
            withToken = true;
        }
        else if (Uri.TryCreate(url, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https") uri = absolute;
        else return null;
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (withToken) request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _token);
        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false) : null;
    }

    private HttpClient? _http;

    /// <summary>
    /// Camera stills come over HTTP, not the WebSocket: <c>/api/camera_proxy/&lt;entity&gt;</c> on the
    /// same host, with the same token (Supervisor: <c>http://supervisor/core/api/...</c>).
    /// </summary>
    public async Task<byte[]?> GetCameraImageAsync(string cameraEntity, CancellationToken ct = default)
    {
        var http = _http ??= new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        using var request = new HttpRequestMessage(HttpMethod.Get, ApiUri("camera_proxy/" + Uri.EscapeDataString(cameraEntity)));
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _token);
        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        return response.IsSuccessStatusCode ? await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false) : null;
    }

    /// <summary>The REST API next to the WebSocket: ws://host/api/websocket → http://host/api/…, ws://supervisor/core/websocket → http://supervisor/core/api/….</summary>
    public Uri ApiUri(string relative)
    {
        var path = _webSocketUri.AbsolutePath;
        var prefix = path.EndsWith("/api/websocket", StringComparison.Ordinal) ? path[..^"/websocket".Length]
            : path.EndsWith("/websocket", StringComparison.Ordinal) ? path[..^"/websocket".Length] + "/api"
            : "/api";
        var scheme = _webSocketUri.Scheme == "wss" ? "https" : "http";
        return new Uri($"{scheme}://{_webSocketUri.Authority}{prefix}/{relative}");
    }

    public Task<JsonElement> CommandAsync(JsonObject command, CancellationToken ct = default) =>
        RequireClient().CommandAsync(command, ct);

    private HaWebSocketClient RequireClient() =>
        _client ?? throw new InvalidOperationException(Status.Message);

    private static string CacheKey(string? urlPath) => urlPath ?? "\0default";

    private void SetStatus(ConnectionStatus status)
    {
        Status = status;
        StatusChanged?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        _life.Cancel();
        if (_client is { } c) await c.DisposeAsync().ConfigureAwait(false);
        _http?.Dispose();
        _life.Dispose();
    }
}
