using System.Text.Json;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Cards;
using SuperHA.Render.Layout;

namespace SuperHA.Render.Tests;

public class CardFeatureTests
{
    private static readonly string DemoDir = Path.Combine(AppContext.BaseDirectory, "demo");
    private static readonly DateTimeOffset Now = DateTimeOffset.Now;

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static async Task<DemoSource> DemoAsync()
    {
        var source = new DemoSource(DemoDir);
        await source.StartAsync();
        return source;
    }

    /// <summary>Draws one card on its own and returns its tap targets.</summary>
    private static List<HitRegion> Draw(Card card, Func<string, EntityState?> states, RenderData? data = null, float width = 340)
    {
        using var bitmap = new SKBitmap(800, 1200);
        using var canvas = new SKCanvas(bitmap);
        var ctx = new RenderContext(canvas, 1, states, Now) { Data = data ?? RenderData.Empty };
        var height = card.Measure(ctx, width);
        card.Draw(ctx, new SKRect(0, 0, width, height));
        return ctx.Hits;
    }

    [Fact]
    public async Task BrightnessFeature_TapsSetTenPercentSteps()
    {
        var source = await DemoAsync();
        var tile = CardFactory.Create(Json("""{"type":"tile","entity":"light.kitchen","features":[{"type":"light-brightness"}]}"""));

        var hits = Draw(tile, source.States.Get);

        var brightness = hits.Where(h => h.Call?.Service == "turn_on").ToList();
        Assert.Equal(10, brightness.Count);
        Assert.Equal(Enumerable.Range(1, 10).Select(i => i * 10), brightness.Select(h => h.Call!.Data!["brightness_pct"]!.GetValue<int>()));
        Assert.Contains(hits, h => h.Action == TapAction.Toggle); // the tile itself still toggles
    }

    [Fact]
    public async Task ThermostatButtons_StepTheTarget_AndModesSwitch()
    {
        var source = await DemoAsync();
        var thermostat = CardFactory.Create(Json("""{"type":"thermostat","entity":"climate.living_room","features":[{"type":"climate-hvac-modes","hvac_modes":["off","heat","cool"]}]}"""));

        var hits = Draw(thermostat, source.States.Get);

        var temps = hits.Where(h => h.Call?.Service == "set_temperature").Select(h => h.Call!.Data!["temperature"]!.GetValue<double>()).Order().ToList();
        Assert.Equal([21.0, 22.0], temps); // 21.5 ± 0.5
        var modes = hits.Where(h => h.Call?.Service == "set_hvac_mode").Select(h => h.Call!.Data!["hvac_mode"]!.GetValue<string>()).ToList();
        Assert.Equal(["off", "cool"], modes); // "heat" is current, so not a target
    }

    [Fact]
    public async Task RangeThermostat_GetsLowAndHighPairs()
    {
        var source = await DemoAsync();
        var hits = Draw(CardFactory.Create(Json("""{"type":"thermostat","entity":"climate.bedroom"}""")), source.States.Get);
        var calls = hits.Where(h => h.Call?.Service == "set_temperature").Select(h => h.Call!.Data!).ToList();
        Assert.Equal(4, calls.Count);
        Assert.All(calls, c => Assert.True(c.ContainsKey("target_temp_low") && c.ContainsKey("target_temp_high")));
    }

    [Fact]
    public async Task DemoSource_ActsOutServiceCalls()
    {
        var source = await DemoAsync();
        await source.CallServiceAsync("light", "turn_on", "light.living_room", new() { ["brightness_pct"] = 40 });
        await source.CallServiceAsync("climate", "set_temperature", "climate.living_room", new() { ["temperature"] = 19.5 });
        await source.CallServiceAsync("climate", "set_hvac_mode", "climate.living_room", new() { ["hvac_mode"] = "cool" });

        Assert.Equal("on", source.States.Get("light.living_room")!.State);
        Assert.Equal(102, source.States.Get("light.living_room")!.GetNumber("brightness"));
        Assert.Equal(19.5, source.States.Get("climate.living_room")!.GetNumber("temperature"));
        Assert.Equal("cool", source.States.Get("climate.living_room")!.State);
    }

    [Fact]
    public async Task StateContent_JoinsParts_AndLightsShowBrightness()
    {
        var source = await DemoAsync();
        var kitchen = source.States.Get("light.kitchen")!;
        Assert.Equal("On · 78 %", Features.StateContent(Json("{}"), kitchen, Now));
        var thermostat = source.States.Get("climate.living_room")!;
        Assert.Equal("Heating", Features.StateContent(Json("""{"state_content":"hvac_action"}"""), thermostat, Now));
        Assert.Equal("Heat · Heating", Features.StateContent(Json("""{"state_content":["state","hvac_action"]}"""), thermostat, Now));
    }

    [Theory]
    [InlineData("""{"type":"custom:vertical-stack-in-card","cards":[]}""", typeof(StackInCard))]
    [InlineData("""{"type":"custom:multiple-entity-row","entity":"sensor.a"}""", typeof(MultipleEntityRowCard))]
    [InlineData("""{"type":"custom:banner-card","heading":"Hi"}""", typeof(BannerCard))]
    [InlineData("""{"type":"custom:teamtracker-card","entity":"sensor.t"}""", typeof(TeamTrackerCard))]
    [InlineData("""{"type":"custom:webrtc-camera","entity":"camera.a"}""", typeof(CameraCard))]
    [InlineData("""{"type":"picture-glance","camera_image":"camera.a","entities":[]}""", typeof(CameraCard))]
    public void CustomCards_HaveNativeVersions(string json, Type expected) =>
        Assert.IsType(expected, CardFactory.Create(Json(json)));

    [Fact]
    public async Task StackInCard_IsItsChildrenWithoutGaps()
    {
        var source = await DemoAsync();
        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);
        var ctx = new RenderContext(canvas, 1, source.States.Get, Now);
        var stack = (StackInCard)CardFactory.Create(Json("""
            {"type":"custom:vertical-stack-in-card","cards":[
              {"type":"custom:banner-card","heading":["mdi:flash","Energy"]},
              {"type":"custom:multiple-entity-row","entity":"sensor.house_power","entities":[{"entity":"sensor.solar_power","name":"Solar"}]}]}
            """));
        Assert.Equal(stack.Children.Sum(c => c.Measure(ctx, 340)), stack.Measure(ctx, 340));
    }

    [Fact]
    public async Task TeamTracker_DrawsEveryGameState()
    {
        var source = await DemoAsync();
        var card = CardFactory.Create(Json("""{"type":"custom:teamtracker-card","entity":"sensor.team_tracker"}"""));
        foreach (var state in (string[])["PRE", "IN", "POST", "BYE", "NOT_FOUND"])
        {
            var s = source.States.Get("sensor.team_tracker")! with { State = state };
            Draw(card, id => id == s.EntityId ? s : null); // must not throw
        }
    }

    [Fact]
    public async Task CameraCards_AskForStills_AndTheCacheLoadsThem()
    {
        var source = await DemoAsync();
        var config = Json("""{"views":[{"cards":[{"type":"custom:webrtc-camera","entity":"camera.front_door"}]}]}""");
        var view = Dashboard.Parse(config).Views[0];
        Assert.Equal(new CameraNeed("camera.front_door"), Assert.Single(DataCache.NeedsOf(view)));

        var data = await new DataCache(source).PrepareAsync(view, Now);
        var still = data.Camera("camera.front_door")!;
        Assert.NotNull(still.Image);
        Assert.Equal(SKColorType.Gray8, still.Image!.ColorType);
        Assert.Equal(960, still.Image.Width);
    }

    [Theory]
    [InlineData("ws://192.0.2.1:8123/api/websocket", "http://192.0.2.1:8123/api/camera_proxy/camera.a")]
    [InlineData("wss://ha.example/api/websocket", "https://ha.example/api/camera_proxy/camera.a")]
    [InlineData("ws://supervisor/core/websocket", "http://supervisor/core/api/camera_proxy/camera.a")]
    public void CameraUrl_SitsNextToTheWebSocket(string ws, string expected) =>
        Assert.Equal(expected, new HaConnection(new Uri(ws), "t").ApiUri("camera_proxy/camera.a").ToString());

    [Theory]
    [InlineData("""{"energy_sources":[{"type":"grid","stat_energy_from":"sensor.in","stat_energy_to":"sensor.out"}]}""")]
    [InlineData("""{"energy_sources":[{"type":"grid","flow_from":[{"stat_energy_from":"sensor.in"}],"flow_to":[{"stat_energy_to":"sensor.out"}]}]}""")]
    public void EnergyPrefs_ReadOldAndNewGridLayouts(string json)
    {
        var prefs = EnergyPrefs.Parse(Json(json));
        Assert.Equal(["sensor.in"], prefs.GridIn);
        Assert.Equal(["sensor.out"], prefs.GridOut);
    }

    [Fact]
    public void EnergyDay_SumsHours_UsesFiveMinuteRowsForTheHourUnderWay_AndComputesUntracked()
    {
        var prefs = EnergyPrefs.Parse(Json("""
            {"energy_sources":[{"type":"grid","stat_energy_from":"g"},{"type":"solar","stat_energy_from":"s"}],
             "device_consumption":[{"stat_consumption":"d1","name":"A"},{"stat_consumption":"d2","name":"B","included_in_stat":"d1"}]}
            """));
        var today = DateTime.Today;
        DateTimeOffset At(int hour, int minute = 0) => new(today.AddHours(hour).AddMinutes(minute));
        var hourly = new Dictionary<string, List<StatisticChange>>
        {
            ["g"] = [new(At(8), At(9), 1.0), new(At(9), At(10), 2.0)],
            ["s"] = [new(At(9), At(10), 0.5)],
            ["d1"] = [new(At(9), At(10), 1.5)],
            ["d2"] = [new(At(9), At(10), 1.0)],
        };
        var recent = new Dictionary<string, List<StatisticChange>>
        {
            ["g"] = [new(At(9, 55), At(10), 9.9), new(At(10, 0), At(10, 5), 0.25), new(At(10, 5), At(10, 10), 0.25)], // 9:55 is already in the hourly row
        };

        var day = EnergyDay.Build(prefs, today, hourly, recent);

        Assert.Equal(3.5, day.FromGrid, 3);   // 1 + 2 + 0.5 from the hour under way (not the 9.9)
        Assert.Equal(4.0, day.Consumption, 3); // grid 3.5 + solar 0.5
        Assert.Equal(0.5, day.Hours[10].FromGrid, 3);
        Assert.Equal(2.5, day.Untracked, 3);   // only top-level devices count: 4.0 − 1.5
    }

    [Fact]
    public async Task EnergyCards_AskForEnergy_AndDrawWithDemoData()
    {
        var source = await DemoAsync();
        var config = Json("""{"views":[{"cards":[{"type":"energy-date-selection"},{"type":"energy-usage-graph","title":"T"},{"type":"energy-sankey"},{"type":"energy-distribution"}]}]}""");
        var view = Dashboard.Parse(config).Views[0];
        Assert.All(view.Cards, c => Assert.Equal(EnergyNeed.Today, Assert.Single(c.Needs)));

        var data = await new DataCache(source).PrepareAsync(view, Now);
        var day = data.Energy!.Day!;
        Assert.True(day.HasSolar && day.HasBattery && day.HasReturn);
        Assert.Equal(6, day.Devices.Count);
        foreach (var card in view.Cards) Draw(card, source.States.Get, data, 680);
    }

    [Fact]
    public void Sankey_StaysInsideItsCard_WhenUntrackedDominates()
    {
        var today = DateTime.Today;
        var hours = Enumerable.Range(0, 24).Select(h => new EnergyHour(new DateTimeOffset(today.AddHours(h)), h == 10 ? 43.2 : 0, 0, 0, 0, 0)).ToList();
        double[] kwh = [8.1, 4.5, 2.2, 0.9, 0.8, 0.8, 0.8, 0.5, 0.4, 0.3, 0.2];
        var devices = kwh.Select((k, i) => (new EnergyDevice($"sensor.d{i}", $"Device {i}", null), k)).ToList();
        var day = new EnergyDay(today, hours, devices, false, false, false);
        var data = new RenderData(new Dictionary<string, IReadOnlyList<CalendarEvent>>(),
            energy: new EnergyState(EnergyPrefs.Parse(Json("{}")), day, Now));

        using var bitmap = new SKBitmap(700, 1400, SKColorType.Gray8, SKAlphaType.Opaque);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        var ctx = new RenderContext(canvas, 1, _ => null, Now) { Data = data };
        var card = CardFactory.Create(Json("""{"type":"energy-sankey","title":"Where the power goes"}"""));
        var height = card.Measure(ctx, 680);
        card.Draw(ctx, new SKRect(0, 0, 680, height));

        Assert.True(day.Untracked > day.Consumption / 2);
        var below = Enumerable.Range((int)height + 2, 200).SelectMany(y => Enumerable.Range(0, 700).Select(x => bitmap.GetPixel(x, y).Red));
        Assert.All(below, red => Assert.Equal(255, red)); // nothing drawn under the card
    }
}

