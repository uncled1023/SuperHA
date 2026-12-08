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
    public async Task BadToken_ReportsRejection()
    {
        await using var ha = new FakeHomeAssistant();
        await using var connection = new HaConnection(Ws(ha), "wrong");
        await connection.StartAsync();

        await FakeHomeAssistant.WaitUntil(() => connection.Status.Message.Contains("rejected"));
        Assert.False(connection.Status.Connected);
    }
}
