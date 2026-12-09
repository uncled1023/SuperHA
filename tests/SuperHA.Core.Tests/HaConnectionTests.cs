using System.Text.Json.Nodes;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Core.Tests;

public class HaConnectionTests
{
    private static Uri Ws(FakeHomeAssistant ha) => HaWebSocketClient.WebSocketUri(ha.BaseUri);

    [Theory]
    [InlineData("http://ha.local:8123", "ws://ha.local:8123/api/websocket")]
    [InlineData("https://example.test/ha/", "wss://example.test/ha/api/websocket")]
    [InlineData("ws://supervisor/core/websocket", "ws://supervisor/core/websocket")]
    public void WebSocketUri_FromBaseUrl(string input, string expected) =>
        Assert.Equal(expected, HaWebSocketClient.WebSocketUri(new Uri(input)).ToString());

    [Fact]
    public async Task Connects_LoadsStates_AndFollowsChanges()
    {
        await using var ha = new FakeHomeAssistant();
        ha.States.Add(FakeHomeAssistant.State("light.kitchen", "off", new JsonObject { ["friendly_name"] = "Kitchen" }));
        ha.States.Add(FakeHomeAssistant.State("sensor.t", "21.5"));

        await using var connection = new HaConnection(Ws(ha), ha.Token);
        await connection.StartAsync();
        await connection.WaitConnectedAsync(TimeSpan.FromSeconds(5));

        Assert.True(connection.Status.Connected);
        Assert.Contains("2026.12.0", connection.Status.Message);
        await FakeHomeAssistant.WaitUntil(() => connection.States.Count == 2);
        Assert.Equal("Kitchen", connection.States.Get("light.kitchen")!.FriendlyName);

        var changed = new List<string>();
        connection.States.Changed += id => { lock (changed) changed.Add(id); };
        await ha.SendEventAsync("state_changed", new JsonObject
        {
            ["entity_id"] = "light.kitchen",
            ["new_state"] = FakeHomeAssistant.State("light.kitchen", "on"),
        });
        await FakeHomeAssistant.WaitUntil(() => connection.States.Get("light.kitchen")?.State == "on");
        Assert.Contains("light.kitchen", changed);

        await ha.SendEventAsync("state_changed", new JsonObject { ["entity_id"] = "sensor.t", ["new_state"] = null });
        await FakeHomeAssistant.WaitUntil(() => connection.States.Get("sensor.t") is null);
    }

    [Fact]
    public async Task ReadsDashboards_CachesConfig_AndDropsCacheOnLovelaceUpdated()
    {
        await using var ha = new FakeHomeAssistant();
        ha.Dashboards[""] = new JsonObject { ["views"] = new JsonArray(new JsonObject { ["title"] = "One" }) };
        ha.Dashboards["tablet"] = new JsonObject { ["views"] = new JsonArray() };

        await using var connection = new HaConnection(Ws(ha), ha.Token);
        await connection.StartAsync();
        await connection.WaitConnectedAsync(TimeSpan.FromSeconds(5));

        var dashboards = await connection.GetDashboardsAsync();
        Assert.Equal([null, "tablet"], dashboards.Select(d => d.UrlPath));

        var config = await connection.GetDashboardConfigAsync(null);
        Assert.Equal("One", config.GetProperty("views")[0].GetProperty("title").GetString());

        ha.Dashboards[""] = new JsonObject { ["views"] = new JsonArray(new JsonObject { ["title"] = "Two" }) };
        Assert.Equal("One", (await connection.GetDashboardConfigAsync(null)).GetProperty("views")[0].GetProperty("title").GetString());

        string? updated = "unset";
        connection.DashboardChanged += p => updated = p;
        await ha.SendEventAsync("lovelace_updated", new JsonObject { ["url_path"] = null });
        await FakeHomeAssistant.WaitUntil(() => updated is null);
        Assert.Equal("Two", (await connection.GetDashboardConfigAsync(null)).GetProperty("views")[0].GetProperty("title").GetString());

        await Assert.ThrowsAsync<DashboardNotFoundException>(() => connection.GetDashboardConfigAsync("missing"));
    }

    [Fact]
    public async Task CallService_SendsTargetEntity()
    {
        await using var ha = new FakeHomeAssistant();
        await using var connection = new HaConnection(Ws(ha), ha.Token);
        await connection.StartAsync();
        await connection.WaitConnectedAsync(TimeSpan.FromSeconds(5));

        await connection.CallServiceAsync("homeassistant", "toggle", "light.kitchen");

        var call = ha.Received.Single(m => m["type"]!.GetValue<string>() == "call_service");
        Assert.Equal("toggle", call["service"]!.GetValue<string>());
        Assert.Equal("light.kitchen", call["target"]!["entity_id"]!.GetValue<string>());
    }

    [Fact]
    public async Task CalendarEvents_AreRequestedWithReturnResponse_AndParsed()
    {
        await using var ha = new FakeHomeAssistant();
        ha.CalendarResponse = new JsonObject
        {
            ["calendar.family"] = new JsonObject
            {
                ["events"] = new JsonArray(
                    new JsonObject { ["start"] = "2026-12-10", ["end"] = "2026-12-11", ["summary"] = "Birthday" },
                    new JsonObject { ["start"] = "2026-12-08T18:30:00+00:00", ["end"] = "2026-12-08T19:30:00+00:00", ["summary"] = "Swim", ["location"] = "Pool" }),
            },
        };
        await using var connection = new HaConnection(Ws(ha), ha.Token);
        await connection.StartAsync();
        await connection.WaitConnectedAsync(TimeSpan.FromSeconds(5));

        var start = new DateTimeOffset(2026, 12, 8, 0, 0, 0, TimeSpan.Zero);
        var events = await connection.GetCalendarEventsAsync(["calendar.family"], start, start.AddDays(7));

        Assert.Equal(["Swim", "Birthday"], events.Select(e => e.Summary)); // sorted by start
        Assert.Equal("Pool", events[0].Location);
        Assert.False(events[0].AllDay);
        Assert.True(events[1].AllDay);
        Assert.Equal(new DateTime(2026, 12, 10), events[1].Start.LocalDateTime);

        var call = ha.Received.Single(m => m["type"]!.GetValue<string>() == "call_service");
        Assert.True(call["return_response"]!.GetValue<bool>());
        Assert.Equal("get_events", call["service"]!.GetValue<string>());
        Assert.Equal("calendar.family", call["target"]!["entity_id"]![0]!.GetValue<string>());
    }

    [Fact]
    public async Task History_And_Forecast_AreRequestedAndParsed()
    {
        await using var ha = new FakeHomeAssistant();
        ha.History = new JsonObject
        {
            ["sensor.t"] = new JsonArray(
                new JsonObject { ["s"] = "20.5", ["a"] = new JsonObject(), ["lu"] = 1765180800.25 },
                new JsonObject { ["s"] = "21", ["lu"] = 1765184400 }),
        };
        ha.ForecastResponse = new JsonObject
        {
            ["weather.home"] = new JsonObject
            {
                ["forecast"] = new JsonArray(new JsonObject
                {
                    ["datetime"] = "2026-12-09T00:00:00+00:00", ["condition"] = "rainy", ["temperature"] = 7.5, ["templow"] = 2.0,
                    ["precipitation_probability"] = 80,
                }),
            },
        };
        await using var connection = new HaConnection(Ws(ha), ha.Token);
        await connection.StartAsync();
        await connection.WaitConnectedAsync(TimeSpan.FromSeconds(5));

        var now = DateTimeOffset.FromUnixTimeSeconds(1765188000);
        var history = await connection.GetHistoryAsync(["sensor.t"], now.AddHours(-24), now);
        Assert.Equal([20.5, 21.0], history["sensor.t"].Select(p => p.Value!.Value));
        Assert.Equal(DateTimeOffset.FromUnixTimeMilliseconds(1765180800250), history["sensor.t"][0].Time);

        var request = ha.Received.Single(m => m["type"]!.GetValue<string>() == "history/history_during_period");
        Assert.True(request["minimal_response"]!.GetValue<bool>());
        Assert.Equal("sensor.t", request["entity_ids"]![0]!.GetValue<string>());

        var forecast = Assert.Single(await connection.GetForecastAsync("weather.home", "daily"));
        Assert.Equal(("rainy", 7.5, 2.0, 80.0), (forecast.Condition, forecast.Temperature, forecast.TemperatureLow, forecast.PrecipitationProbability));
        var call = ha.Received.Single(m => m["domain"]?.GetValue<string>() == "weather");
        Assert.Equal("daily", call["service_data"]!["type"]!.GetValue<string>());
        Assert.True(call["return_response"]!.GetValue<bool>());
    }

    [Fact]
    public void HistoryAttributes_AreParsed_AndCarriedForwardWhenLeftOut()
    {
        using var doc = System.Text.Json.JsonDocument.Parse("""
            {"climate.nest":[
              {"s":"heat_cool","a":{"current_temperature":68,"hvac_action":"heating"},"lu":1765180800},
              {"s":"heat_cool","lu":1765184400},
              {"s":"heat_cool","a":{"current_temperature":69,"hvac_action":"idle"},"lu":1765188000}]}
            """);
        var points = HistoryPoint.ParseHistory(doc.RootElement)["climate.nest"];
        Assert.Equal([68.0, 68.0, 69.0], points.Select(p => p.Number("current_temperature")!.Value));
        Assert.Equal(["heating", "heating", "idle"], points.Select(p => p.Text("hvac_action")));
    }

    [Fact]
    public async Task HistoryWithAttributes_TurnsOffMinimalResponse()
    {
        await using var ha = new FakeHomeAssistant();
        await using var connection = new HaConnection(Ws(ha), ha.Token);
        await connection.StartAsync();
        await connection.WaitConnectedAsync(TimeSpan.FromSeconds(5));

        var now = DateTimeOffset.UtcNow;
        await connection.GetHistoryAsync(["climate.nest"], now.AddHours(-1), now, withAttributes: true);

        var request = ha.Received.Single(m => m["type"]!.GetValue<string>() == "history/history_during_period");
        Assert.False(request["minimal_response"]!.GetValue<bool>());
        Assert.False(request["no_attributes"]!.GetValue<bool>());
    }

    [Fact]
    public async Task BadToken_ReportsRejection()
    {
        await using var ha = new FakeHomeAssistant();
        await using var connection = new HaConnection(Ws(ha), "wrong");
        await connection.StartAsync();

        await FakeHomeAssistant.WaitUntil(() => connection.Status.Message.Contains("rejected"));
        Assert.False(connection.Status.Connected);
    }
}
