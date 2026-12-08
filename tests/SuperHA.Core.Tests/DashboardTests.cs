using System.Globalization;
using System.Text.Json;
using SuperHA.Core.Dashboard;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Core.Tests;

public class DashboardTests
{
    private static EntityState State(string id, string state, string? unit = null) => new()
    {
        EntityId = id,
        State = state,
        Attributes = unit is null ? [] : new() { ["unit_of_measurement"] = JsonSerializer.SerializeToElement(unit) },
    };

    [Theory]
    [InlineData("21.46", "°C", "21.5 °C")]
    [InlineData("1234.6", "W", "1235 W")]
    [InlineData("on", null, "On")]
    [InlineData("not_home", null, "Away")]
    [InlineData("unavailable", null, "—")]
    [InlineData("heat_cool", null, "Heat Cool")]
    public void Value_FormatsState(string state, string? unit, string expected)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Assert.Equal(expected, TileFormatter.Value(State("sensor.x", state, unit)));
    }

    [Fact]
    public void IsToggleable_OnlyForAvailableSwitchLikeDomains()
    {
        Assert.True(TileFormatter.IsToggleable(State("light.kitchen", "off")));
        Assert.False(TileFormatter.IsToggleable(State("light.kitchen", "unavailable")));
        Assert.False(TileFormatter.IsToggleable(State("sensor.temp", "20")));
    }

    [Fact]
    public void ParseEntityList_IgnoresBlanksAndComments()
    {
        var tiles = DashboardConfig.ParseEntityList("light.a\r\n\n# heading\n  sensor.b  \n");
        Assert.Equal(["light.a", "sensor.b"], tiles.Select(t => t.EntityId));
    }

    [Fact]
    public void Config_RoundTripsThroughJson_AndSurvivesGarbage()
    {
        var config = new DashboardConfig { Title = "Upstairs", RefreshSeconds = 120, Tiles = [new("light.a", "Lamp")] };

        var back = DashboardConfig.FromJson(config.ToJson());

        Assert.Equal("Upstairs", back.Title);
        Assert.Equal(120, back.RefreshSeconds);
        Assert.Equal(new TileConfig("light.a", "Lamp"), Assert.Single(back.Tiles));
        Assert.Empty(DashboardConfig.FromJson("{not json").Tiles);
    }
}
