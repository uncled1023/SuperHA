using System.Text.Json;

namespace SuperHA.Core.HomeAssistant;

/// <summary>
/// Where dashboards and states come from: a live Home Assistant (<see cref="HaConnection"/>)
/// or canned demo files (<see cref="DemoSource"/>). The renderer only ever sees this.
/// </summary>
public interface IDashboardSource : IAsyncDisposable
{
    StateStore States { get; }

    ConnectionStatus Status { get; }

    /// <summary>A dashboard's Lovelace config changed. The argument is its url_path (null for the default one).</summary>
    event Action<string?>? DashboardChanged;

    /// <summary>Connection state changed (connected, lost, error).</summary>
    event Action? StatusChanged;

    Task StartAsync(CancellationToken ct = default);

    Task<IReadOnlyList<DashboardInfo>> GetDashboardsAsync(CancellationToken ct = default);

    /// <summary>The raw Lovelace config (<c>{"views": [...]}</c>) of a dashboard; null url_path is the default dashboard.</summary>
    Task<JsonElement> GetDashboardConfigAsync(string? urlPath, CancellationToken ct = default);

    /// <summary>Calls a service on one entity, with optional service data (e.g. <c>{"brightness_pct": 40}</c>).</summary>
    Task CallServiceAsync(string domain, string service, string entityId, System.Text.Json.Nodes.JsonObject? data = null,
        CancellationToken ct = default);

    /// <summary>Events of the given calendar entities between two times (<c>calendar.get_events</c>).</summary>
    Task<IReadOnlyList<CalendarEvent>> GetCalendarEventsAsync(IReadOnlyCollection<string> calendars, DateTimeOffset start,
        DateTimeOffset end, CancellationToken ct = default);

    /// <summary>
    /// Recorded states of these entities between two times (<c>history/history_during_period</c>).
    /// With <paramref name="withAttributes"/> every point carries its attributes (heavier; for thermostats).
    /// </summary>
    Task<IReadOnlyDictionary<string, List<HistoryPoint>>> GetHistoryAsync(IReadOnlyCollection<string> entityIds,
        DateTimeOffset start, DateTimeOffset end, bool withAttributes = false, CancellationToken ct = default);

    /// <summary>A weather entity's forecast (<c>weather.get_forecasts</c>); <paramref name="type"/> is daily, hourly or twice_daily.</summary>
    Task<IReadOnlyList<ForecastItem>> GetForecastAsync(string weatherEntity, string type, CancellationToken ct = default);

    /// <summary>The energy dashboard settings (<c>energy/get_prefs</c>): sources and tracked devices.</summary>
    Task<JsonElement> GetEnergyPrefsAsync(CancellationToken ct = default);

    /// <summary>
    /// How much each statistic changed per period (<c>recorder/statistics_during_period</c>, type
    /// <c>change</c>, energy in kWh). <paramref name="period"/> is "5minute", "hour" or "day".
    /// </summary>
    Task<IReadOnlyDictionary<string, List<StatisticChange>>> GetStatisticsAsync(IReadOnlyCollection<string> statisticIds,
        DateTimeOffset start, DateTimeOffset end, string period, CancellationToken ct = default);

    /// <summary><c>energy/info</c>: the cost statistics HA makes from prices (<c>cost_sensors</c>) and solar forecast domains.</summary>
    Task<JsonElement> GetEnergyInfoAsync(CancellationToken ct = default);

    /// <summary>The currency set in HA (USD, EUR...), or null.</summary>
    Task<string?> GetCurrencyAsync(CancellationToken ct = default);

    /// <summary>The CO2 Signal (Electricity Maps) grid fossil fuel percentage sensor, or null if that integration isn't set up.</summary>
    Task<string?> GetCo2SignalEntityAsync(CancellationToken ct = default);

    /// <summary>
    /// Grid energy that came from fossil fuels per period (<c>energy/fossil_energy_consumption</c>),
    /// from these energy statistics and the fossil percentage statistic.
    /// </summary>
    Task<IReadOnlyDictionary<DateTimeOffset, double>> GetFossilEnergyAsync(IReadOnlyCollection<string> energyStatisticIds, string co2StatisticId,
        DateTimeOffset start, DateTimeOffset end, string period, CancellationToken ct = default);

    /// <summary>Solar production forecasts (<c>energy/solar_forecast</c>): <c>{"entry_id": {"wh_hours": {time: Wh}}}</c>.</summary>
    Task<JsonElement> GetSolarForecastAsync(CancellationToken ct = default);

    /// <summary>
    /// Long-term statistics per period (<c>recorder/statistics_during_period</c>) with the given
    /// <paramref name="types"/> (mean, min, max, sum, state, change). <paramref name="period"/> is
    /// "5minute", "hour", "day", "week" or "month".
    /// </summary>
    Task<IReadOnlyDictionary<string, List<StatisticRow>>> GetStatisticRowsAsync(IReadOnlyCollection<string> statisticIds,
        DateTimeOffset start, DateTimeOffset end, string period, IReadOnlyCollection<string> types, CancellationToken ct = default);

    /// <summary>
    /// One statistic over a period (<c>recorder/statistic_during_period</c>). <paramref name="period"/>
    /// is the statistic card's own <c>period</c> (<c>{"calendar": {"period": "month"}}</c>, <c>fixed_period</c> or <c>rolling_window</c>).
    /// </summary>
    Task<StatisticValue?> GetStatisticValueAsync(string statisticId, System.Text.Json.Nodes.JsonObject period, string type,
        CancellationToken ct = default);

    /// <summary>The items of a to-do list entity (<c>todo/item/list</c>).</summary>
    Task<IReadOnlyList<TodoItem>> GetTodoItemsAsync(string todoEntity, CancellationToken ct = default);

    /// <summary>Logbook entries of these entities between two times (<c>logbook/get_events</c>), newest first.</summary>
    Task<IReadOnlyList<LogbookEntry>> GetLogbookAsync(IReadOnlyCollection<string> entityIds, DateTimeOffset start, DateTimeOffset end,
        CancellationToken ct = default);

    /// <summary>Areas and which area each entity is in.</summary>
    Task<AreaRegistry> GetAreasAsync(CancellationToken ct = default);

    /// <summary>A still image from a camera entity (<c>/api/camera_proxy</c>), or null if there isn't one.</summary>
    Task<byte[]?> GetCameraImageAsync(string cameraEntity, CancellationToken ct = default);

    /// <summary>
    /// An entity picture (e.g. a media player's artwork). HA-relative paths (<c>/api/...</c>) are
    /// fetched with the token; absolute URLs are fetched without it, so the token never leaves HA.
    /// </summary>
    Task<byte[]?> GetImageAsync(string url, CancellationToken ct = default);

    /// <summary>Any other WebSocket command (e.g. managing dashboard resources). Not available with demo data.</summary>
    Task<JsonElement> CommandAsync(System.Text.Json.Nodes.JsonObject command, CancellationToken ct = default);
}

/// <param name="UrlPath">null for the default dashboard.</param>
public sealed record DashboardInfo(string? UrlPath, string Title);

public sealed record ConnectionStatus(bool Connected, string Message)
{
    public static readonly ConnectionStatus Starting = new(false, "Connecting…");
}

/// <summary>The dashboard is in auto-generated mode, so it has no config to read.</summary>
public sealed class DashboardNotFoundException(string? urlPath)
    : Exception(urlPath is null
        ? "The default dashboard is auto-generated. Take control of it in HA, or pick another dashboard."
        : $"Dashboard '{urlPath}' has no config.");
