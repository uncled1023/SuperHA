using System.Globalization;
using System.Text.Json;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Core.Tests;

public class CoreTests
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
    [InlineData("armed_home", null, "Armed Home")]
    public void Value_FormatsState(string state, string? unit, string expected)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Assert.Equal(expected, StateFormatter.Value(State("sensor.x", state, unit)));
    }

    [Fact]
    public void Toggleable_And_Active()
    {
        Assert.True(StateFormatter.IsToggleable(State("light.kitchen", "off")));
        Assert.False(StateFormatter.IsToggleable(State("light.kitchen", "unavailable")));
        Assert.False(StateFormatter.IsToggleable(State("sensor.temp", "20")));
        Assert.True(StateFormatter.IsActive(State("lock.door", "unlocked")));
        Assert.False(StateFormatter.IsActive(State("lock.door", "locked")));
    }

    [Fact]
    public async Task ChangeThrottle_CollapsesBursts()
    {
        var fired = 0;
        using var throttle = new ChangeThrottle(TimeSpan.FromMilliseconds(300), () => Interlocked.Increment(ref fired));

        for (var i = 0; i < 50; i++) throttle.Signal();
        await Task.Delay(150);
        Assert.Equal(1, fired); // first signal fires straight away

        for (var i = 0; i < 50; i++) throttle.Signal();
        await Task.Delay(100);
        Assert.Equal(1, fired); // the rest wait out the interval...
        await Task.Delay(300);
        Assert.Equal(2, fired); // ...and arrive as one
    }

    [Fact]
    public async Task DemoSource_ServesFilesAndToggles()
    {
        var dir = Directory.CreateTempSubdirectory();
        await File.WriteAllTextAsync(Path.Combine(dir.FullName, "states.json"),
            """[{"entity_id":"light.a","state":"off","attributes":{}}]""");
        await File.WriteAllTextAsync(Path.Combine(dir.FullName, "dashboard-default.json"), """{"views":[]}""");
        await File.WriteAllTextAsync(Path.Combine(dir.FullName, "dashboard-tablet.json"), """{"views":[]}""");

        await using var demo = new DemoSource(dir.FullName);
        await demo.StartAsync();

        Assert.Equal([null, "tablet"], (await demo.GetDashboardsAsync()).Select(d => d.UrlPath));
        await demo.CallServiceAsync("homeassistant", "toggle", "light.a");
        Assert.Equal("on", demo.States.Get("light.a")!.State);
        await Assert.ThrowsAsync<DashboardNotFoundException>(() => demo.GetDashboardConfigAsync("nope"));
    }
}
