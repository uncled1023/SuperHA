using System.Text.Json;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Layout;

namespace SuperHA.Render.Tests;

/// <summary>The header: view tabs, the settings gear, and the stepper when tabs don't fit.</summary>
public class HeaderTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Now;

    private static Dashboard Views(params string[] titles) =>
        Dashboard.Parse(JsonDocument.Parse(JsonSerializer.Serialize(new { views = titles.Select(t => new { title = t, cards = Array.Empty<object>() }) })).RootElement.Clone());

    private static RenderResult Render(Dashboard dashboard, int view, DeviceProfile? device = null, bool settings = true) =>
        DashboardRenderer.RenderPng(device ?? DeviceProfile.Nomad, dashboard, new RenderOptions(view, Now, SettingsButton: settings), _ => null).Result;

    [Fact]
    public void Tabs_GoToTheOtherViews()
    {
        var hits = Render(Views("Home", "Everyday", "Energy"), 1).Hits;
        var targets = hits.Where(h => h.Action == TapAction.ShowView).Select(h => h.Target).Order().ToList();
        Assert.Equal([0, 2], targets); // not the one already showing
        Assert.All(hits.Where(h => h.Action == TapAction.ShowView), h => Assert.True(h.Rect.Top < 120)); // in the header
    }

    [Fact]
    public void OneView_HasNoTabs_ButHasTheGear()
    {
        var hits = Render(Views("Home"), 0).Hits;
        Assert.DoesNotContain(hits, h => h.Action == TapAction.ShowView);
        var gear = Assert.Single(hits, h => h.Action == TapAction.Settings);
        Assert.True(gear.Rect.Left > DeviceProfile.Nomad.Width / 2); // beside the clock
        Assert.DoesNotContain(Render(Views("Home"), 0, settings: false).Hits, h => h.Action == TapAction.Settings);
    }

    [Fact]
    public void TooManyTabs_BecomeAStepper_ThatWrapsAround()
    {
        var many = Views("Living room", "Kitchen", "Bedrooms", "Energy usage", "Network", "Cameras", "Climate", "Weather");
        var hits = Render(many, 0).Hits.Where(h => h.Action == TapAction.ShowView).ToList();
        Assert.Equal(2, hits.Count);
        Assert.Equal([1, 7], hits.Select(h => h.Target).Order().ToList()); // next, and previous wrapping to the last
    }

    [Fact]
    public void DemoDashboard_HasTabsForItsViews()
    {
        var source = new DemoSource(Path.Combine(AppContext.BaseDirectory, "demo"));
        var dashboard = Dashboard.Parse(source.GetDashboardConfigAsync(null).GetAwaiter().GetResult());
        Assert.True(dashboard.Views.Count >= 3);
        var hits = Render(dashboard, 0).Hits;
        Assert.Equal(dashboard.Views.Count - 1, hits.Count(h => h.Action == TapAction.ShowView));
    }

    [Fact]
    public async Task WatchedEntities_AreTheConfigsPlusWhatCardsFindThemselves()
    {
        var source = new DemoSource(Path.Combine(AppContext.BaseDirectory, "demo"));
        await source.StartAsync();
        var view = View.Parse(JsonDocument.Parse("""
            {"cards":[{"type":"tile","entity":"light.kitchen"},
                      {"type":"entities","entities":["sensor.outdoor_temperature",{"entity":"lock.front_door"}]},
                      {"type":"area","area":"hallway"}]}
            """).RootElement.Clone());

        var before = view.WatchedEntities(RenderData.Empty); // registry not loaded yet: the config's own entities
        Assert.Equal(["light.kitchen", "lock.front_door", "sensor.outdoor_temperature"], before.Order().ToList());

        var data = await new DataCache(source).PrepareAsync(view, Now);
        var after = view.WatchedEntities(data);
        Assert.Contains("light.hallway", after);            // in the hallway area, not in the config
        Assert.Contains("binary_sensor.hallway_motion", after);
        Assert.DoesNotContain("light.living_room", after);  // another area
    }
}
