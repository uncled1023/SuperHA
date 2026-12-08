using System.Text.Json;

namespace SuperHA.Core.HomeAssistant;

/// <summary>
/// Serves a dashboard and states from JSON files instead of a live HA, for development,
/// tests and trying the renderer without a token. A folder holds <c>states.json</c>
/// (a <c>get_states</c> result) and one or more <c>dashboard-*.json</c> Lovelace configs;
/// <c>dashboard-default.json</c> is the default dashboard.
/// </summary>
public sealed class DemoSource(string folder) : IDashboardSource
{
    public StateStore States { get; } = new();

    public ConnectionStatus Status { get; private set; } = ConnectionStatus.Starting;

    public event Action<string?>? DashboardChanged { add { } remove { } }
    public event Action? StatusChanged;

    public async Task StartAsync(CancellationToken ct = default)
    {
        await using var stream = File.OpenRead(Path.Combine(folder, "states.json"));
        States.ReplaceAll(await JsonSerializer.DeserializeAsync(stream, HaJsonContext.Default.ListEntityState, ct) ?? []);
        Status = new ConnectionStatus(true, $"Demo data from {Path.GetFileName(Path.GetFullPath(folder))}");
        StatusChanged?.Invoke();
    }

    public Task<IReadOnlyList<DashboardInfo>> GetDashboardsAsync(CancellationToken ct = default)
    {
        IReadOnlyList<DashboardInfo> list = Directory.GetFiles(folder, "dashboard-*.json")
            .Select(f => Path.GetFileNameWithoutExtension(f)["dashboard-".Length..])
            .OrderBy(n => n == "default" ? "" : n, StringComparer.Ordinal)
            .Select(n => n == "default" ? new DashboardInfo(null, "Overview (default)") : new DashboardInfo(n, StateFormatter.Titleize(n)))
            .ToList();
        return Task.FromResult(list);
    }

    public async Task<JsonElement> GetDashboardConfigAsync(string? urlPath, CancellationToken ct = default)
    {
        var path = Path.Combine(folder, $"dashboard-{urlPath ?? "default"}.json");
        if (!File.Exists(path)) throw new DashboardNotFoundException(urlPath);
        await using var stream = File.OpenRead(path);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);
        return doc.RootElement.Clone();
    }

    /// <summary>Toggles in memory so taps can be tried out without HA.</summary>
    public Task CallServiceAsync(string domain, string service, string entityId, CancellationToken ct = default)
    {
        if (service == "toggle" && States.Get(entityId) is { } s && s.State is "on" or "off")
            States.Set(s with { State = s.State == "on" ? "off" : "on", LastChanged = DateTimeOffset.Now });
        return Task.CompletedTask;
    }

    public Task<JsonElement> CommandAsync(System.Text.Json.Nodes.JsonObject command, CancellationToken ct = default) =>
        throw new NotSupportedException("Not available with demo data.");

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
