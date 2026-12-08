using System.Net;
using System.Text;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Core.Tests;

public class HaClientTests
{
    private const string StatesJson = """
        [
          {"entity_id":"sensor.living_room_temperature","state":"21.46",
           "attributes":{"unit_of_measurement":"°C","friendly_name":"Living room"},
           "last_changed":"2026-12-08T10:00:00+00:00","last_updated":"2026-12-08T10:00:00+00:00"},
          {"entity_id":"light.kitchen","state":"on","attributes":{"friendly_name":"Kitchen"},
           "last_changed":"2026-12-08T09:00:00+00:00","last_updated":"2026-12-08T09:00:00+00:00"}
        ]
        """;

    [Fact]
    public async Task GetStates_ParsesResponse_AndSendsBearerToken()
    {
        var handler = new FakeHandler(StatesJson);
        using var client = new HaClient(new Uri("http://ha.test:8123"), "secret", handler);

        var states = await client.GetStatesAsync();

        Assert.Equal(2, states.Count);
        Assert.Equal("Living room", states[0].FriendlyName);
        Assert.Equal("°C", states[0].Unit);
        Assert.Equal("light", states[1].Domain);
        Assert.Equal("Bearer secret", handler.LastRequest!.Headers.Authorization!.ToString());
        Assert.Equal("http://ha.test:8123/api/states", handler.LastRequest.RequestUri!.ToString());
    }

    [Fact]
    public async Task GetStates_ForIds_KeepsRequestedOrder_AndSkipsMissing()
    {
        using var client = new HaClient(new Uri("http://ha.test:8123"), "t", new FakeHandler(StatesJson));

        var states = await client.GetStatesAsync(
            ["light.kitchen", "sensor.missing", "sensor.living_room_temperature"]);

        Assert.Equal(["light.kitchen", "sensor.living_room_temperature"], states.Select(s => s.EntityId));
    }

    [Fact]
    public async Task BaseUrl_WithPath_KeepsPath()
    {
        var handler = new FakeHandler("[]");
        using var client = new HaClient(new Uri("https://example.test/ha"), "t", handler);

        await client.GetStatesAsync();

        Assert.Equal("https://example.test/ha/api/states", handler.LastRequest!.RequestUri!.ToString());
    }

    [Fact]
    public async Task Toggle_PostsEntityId()
    {
        var handler = new FakeHandler("[]");
        using var client = new HaClient(new Uri("http://ha.test:8123"), "t", handler);

        await client.ToggleAsync("light.kitchen");

        Assert.Equal(HttpMethod.Post, handler.LastRequest!.Method);
        Assert.Equal("http://ha.test:8123/api/services/homeassistant/toggle", handler.LastRequest.RequestUri!.ToString());
        Assert.Equal("""{"entity_id":"light.kitchen"}""", handler.LastBody);
    }

    private sealed class FakeHandler(string response) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastRequest = request;
            LastBody = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(response, Encoding.UTF8, "application/json"),
            };
        }
    }
}
