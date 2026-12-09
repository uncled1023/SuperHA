using System.Text.Json;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Cards;
using SuperHA.Render.Layout;

namespace SuperHA.Render.Tests;

public class RenderTests
{
    private static readonly string DemoDir = Path.Combine(AppContext.BaseDirectory, "demo");
    // Demo calendar events are relative to the real today, so renders use the real clock.
    private static readonly DateTimeOffset Now = DateTimeOffset.Now;

    private static async Task<(DemoSource Source, Dashboard Dashboard)> LoadAsync(string? urlPath)
    {
        var source = new DemoSource(DemoDir);
        await source.StartAsync();
        return (source, Dashboard.Parse(await source.GetDashboardConfigAsync(urlPath)));
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [Theory]
    [InlineData(null, "nomad", false)]
    [InlineData(null, "nomad", true)]
    [InlineData(null, "manta", false)]
    [InlineData("classic", "nomad", false)]
    [InlineData("classic", "manta", true)]
    public async Task DemoDashboards_RenderToPng_WithTapTargets(string? urlPath, string deviceId, bool landscape)
    {
        var (source, dashboard) = await LoadAsync(urlPath);
        var device = DeviceProfile.Find(deviceId);
        if (landscape) device = device.Landscape();

        var data = await new DataCache(source).PrepareAsync(dashboard.Views[0], Now);
        var (png, result) = DashboardRenderer.RenderPng(device, dashboard, new RenderOptions(0, Now, "Demo", Data: data), source.States.Get);

        using var decoded = SKBitmap.Decode(png);
        Assert.Equal(device.Width, decoded.Width);
        Assert.Equal(device.Height, decoded.Height);
        Assert.NotEmpty(result.Hits);
        Assert.All(result.Hits, h => Assert.True(h.Rect.Right <= device.Width + 1 && h.Rect.Bottom <= device.Height + 1));

        // Kept next to the test binaries so the output can be looked at by eye.
        var dir = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "previews"));
        var name = $"{urlPath ?? "default"}-{deviceId}-{(landscape ? "landscape" : "portrait")}";
        await File.WriteAllBytesAsync(Path.Combine(dir.FullName, name + ".png"), png);
        for (var page = 1; page < result.PageCount; page++)
        {
            var (more, _) = DashboardRenderer.RenderPng(device, dashboard, new RenderOptions(0, Now, "Demo", Page: page, Data: data), source.States.Get);
            await File.WriteAllBytesAsync(Path.Combine(dir.FullName, $"{name}-page{page + 1}.png"), more);
        }
    }

    [Fact]
    public async Task TogglesAreTappable_SensorsAreNot()
    {
        var (source, dashboard) = await LoadAsync(null);
        var first = DashboardRenderer.RenderPng(DeviceProfile.Nomad, dashboard, new RenderOptions(0, Now), source.States.Get).Result;
        var hits = Enumerable.Range(0, first.PageCount)
            .SelectMany(p => DashboardRenderer.RenderPng(DeviceProfile.Nomad, dashboard, new RenderOptions(0, Now, Page: p), source.States.Get).Result.Hits)
            .ToList();

        Assert.Contains(hits, h => h.EntityId == "light.kitchen" && h.Action == TapAction.Toggle);
        Assert.Contains(hits, h => h.EntityId == "switch.coffee_machine");
        Assert.DoesNotContain(hits, h => h.EntityId == "sensor.living_room_temperature");
    }

    [Fact]
    public async Task StrategyView_ShowsMessage_InsteadOfCrashing()
    {
        var (source, dashboard) = await LoadAsync("classic");
        var (png, result) = DashboardRenderer.RenderPng(DeviceProfile.Nomad, dashboard, new RenderOptions(1, Now), source.States.Get);
        Assert.NotEmpty(png);
        // Nothing on the page to tap; only the header's tabs (to get back to a real view) and gear.
        Assert.All(result.Hits, h => Assert.Contains(h.Action, new[] { TapAction.ShowView, TapAction.Settings }));
        Assert.Contains(result.Hits, h => h is { Action: TapAction.ShowView, Target: 0 });
    }

    [Fact]
    public void UnknownCards_FallBack_ToTheirEntities()
    {
        var card = CardFactory.Create(Json("""{"type":"custom:thing","rows":[{"entity":"light.a"},{"entities":["sensor.b",{"entity":"sensor.c"}]}]}"""));
        Assert.IsType<FallbackCard>(card);
        Assert.Equal(["light.a", "sensor.b", "sensor.c"], card.Config.FindEntityIds());
    }

    [Theory]
    [InlineData("""{"type":"tile","entity":"light.a"}""", 6)]
    [InlineData("""{"type":"tile","entity":"light.a","grid_options":{"columns":"full"}}""", 12)]
    [InlineData("""{"type":"tile","entity":"light.a","layout_options":{"grid_columns":4}}""", 12)]
    [InlineData("""{"type":"heading","heading":"x"}""", 12)]
    public void GridColumns_FollowHaDefaultsAndOverrides(string json, int expected) =>
        Assert.Equal(expected, CardFactory.Create(Json(json)).GridColumns);

    [Theory]
    [InlineData(702, 2)]   // Nomad upright
    [InlineData(936, 3)]   // Nomad on its side
    [InlineData(1280, 4)]  // Manta on its side
    public void MasonryColumns_DependOnWidth(float width, int expected) =>
        Assert.Equal(expected, ViewLayout.ColumnCount(width, 300, 4));

    [Fact]
    public void Conditions_AreEvaluatedAgainstStates()
    {
        var states = new Dictionary<string, EntityState>
        {
            ["person.sam"] = new() { EntityId = "person.sam", State = "not_home" },
            ["sensor.t"] = new() { EntityId = "sensor.t", State = "25" },
        };
        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);
        var ctx = new RenderContext(canvas, 1, id => states.GetValueOrDefault(id), Now);

        Assert.True(ConditionalCard.Met(ctx, Json("""{"condition":"state","entity":"person.sam","state_not":"home"}""")));
        Assert.True(ConditionalCard.Met(ctx, Json("""{"entity":"person.sam","state":["away","not_home"]}""")));
        Assert.False(ConditionalCard.Met(ctx, Json("""{"condition":"numeric_state","entity":"sensor.t","below":20}""")));
        Assert.True(ConditionalCard.Met(ctx, Json("""{"condition":"or","conditions":[{"condition":"numeric_state","entity":"sensor.t","above":20},{"condition":"state","entity":"x.y","state":"on"}]}""")));
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("", 0)]
    [InlineData("1", 1)]
    [InlineData("energy", 1)]
    [InlineData("9", 0)]
    [InlineData("nope", 0)]
    public void FindView_TakesPathOrIndex_LikeHaUrls(string? segment, int expected)
    {
        var dashboard = Dashboard.Parse(Json("""{"views":[{"path":"home"},{"path":"energy"}]}"""));
        Assert.Equal(expected, dashboard.FindView(segment));
    }

    [Theory]
    [InlineData(0, 100, 0)]      // fits on page 1
    [InlineData(450, 100, 500)]  // would cross the break: next page
    [InlineData(500, 100, 500)]  // already at the top of page 2
    [InlineData(450, 700, 450)]  // taller than a page: stays, gets split
    public void Fit_MovesBlocksOffPageBreaks(float y, float h, float expected) =>
        Assert.Equal(expected, ViewLayout.Fit(y, h, 500));

    [Theory]
    [InlineData(null, 320)]
    [InlineData(null, 500)]
    [InlineData("classic", 400)]
    [InlineData("classic", 700)]
    public async Task Arrange_NeverSplitsACardThatFitsOnAPage(string? urlPath, float pageHeight)
    {
        var (source, dashboard) = await LoadAsync(urlPath);
        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);
        var ctx = new RenderContext(canvas, 1, source.States.Get, Now);

        var arrangement = ViewLayout.Arrange(ctx, dashboard.Views[0], 686, pageHeight);

        Assert.True(arrangement.Pages > 1);
        foreach (var (card, rect) in arrangement.Cards.Where(p => p.Rect.Height <= pageHeight))
            Assert.Equal(Math.Floor(rect.Top / pageHeight + 0.0001), Math.Floor((rect.Bottom - 0.5) / pageHeight));

        // A section heading is never stranded at the bottom of a page.
        var cards = arrangement.Cards;
        for (var i = 0; i + 1 < cards.Count; i++)
        {
            if (cards[i].Card is not HeadingCard || cards[i + 1].Card is HeadingCard) continue;
            if (Math.Abs(cards[i + 1].Rect.Left - cards[i].Rect.Left) > 1 || cards[i + 1].Rect.Top < cards[i].Rect.Top) continue;
            Assert.Equal(Math.Floor(cards[i].Rect.Top / pageHeight + 0.0001), Math.Floor(cards[i + 1].Rect.Top / pageHeight + 0.0001));
        }
    }

    [Fact]
    public async Task LongView_IsPaged_WithPageArrows()
    {
        var (source, dashboard) = await LoadAsync("classic");
        var first = DashboardRenderer.RenderPng(DeviceProfile.Nomad, dashboard, new RenderOptions(0, Now), source.States.Get).Result;
        Assert.True(first.PageCount > 1);
        Assert.Equal(0, first.Page);
        Assert.Contains(first.Hits, h => h.Action == TapAction.PageNext);
        Assert.DoesNotContain(first.Hits, h => h.Action == TapAction.PagePrevious);

        var (png, last) = DashboardRenderer.RenderPng(DeviceProfile.Nomad, dashboard, new RenderOptions(0, Now, Page: 99), source.States.Get);
        Assert.Equal(first.PageCount - 1, last.Page); // clamped
        Assert.Contains(last.Hits, h => h.Action == TapAction.PagePrevious);
        Assert.DoesNotContain(last.Hits, h => h.Action == TapAction.PageNext);

        var dir = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "previews"));
        await File.WriteAllBytesAsync(Path.Combine(dir.FullName, "classic-nomad-portrait-lastpage.png"), png);
    }

    [Fact]
    public async Task CalendarCards_AreAgendas_FedByTheCache()
    {
        var (source, dashboard) = await LoadAsync(null);
        var view = dashboard.Views[0];
        var agenda = Assert.Single(view.AllCards().OfType<AgendaCard>());
        Assert.Equal(["calendar.family", "calendar.work"], agenda.Calendar!.Calendars);
        Assert.Equal(5, agenda.Calendar.Days);

        var data = await new DataCache(source).PrepareAsync(view, Now);
        var events = data.Events(agenda.Calendar.Calendars)!;
        Assert.Contains(events, e => e.Summary == "Swimming lesson");
        Assert.DoesNotContain(events, e => e.Summary == "Football match" && e.Start > Now.AddDays(6));

        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);
        var loading = new RenderContext(canvas, 1, source.States.Get, Now).Measure(agenda, 400);
        var loaded = new RenderContext(canvas, 1, source.States.Get, Now) { Data = data }.Measure(agenda, 400);
        Assert.True(loaded > loading * 3, "the agenda grows once events arrive");
    }

    [Theory]
    [InlineData("""{"type":"calendar","entities":["calendar.a"]}""")]
    [InlineData("""{"type":"custom:atomic-calendar-revive","entities":[{"entity":"calendar.a"}],"maxDaysToShow":3}""")]
    [InlineData("""{"type":"custom:calendar-card-pro","entities":["calendar.a"],"days_to_show":3}""")]
    [InlineData("""{"type":"custom:week-planner-card","calendars":[{"entity":"calendar.a"}],"days":3}""")]
    public void CalendarCardTypes_MapToAgenda(string json)
    {
        var card = Assert.IsType<AgendaCard>(CardFactory.Create(Json(json)));
        Assert.Equal(["calendar.a"], card.Calendar!.Calendars);
    }

    [Theory]
    [InlineData("""{"type":"sensor","entity":"sensor.a","graph":"line","hours_to_show":6}""", typeof(EntityCard), 6)]
    [InlineData("""{"type":"history-graph","entities":["sensor.a",{"entity":"binary_sensor.b"}]}""", typeof(HistoryGraphCard), 24)]
    [InlineData("""{"type":"custom:mini-graph-card","entities":["sensor.a"],"hours_to_show":48}""", typeof(MiniGraphCard), 48)]
    public void GraphCards_AskForHistory(string json, Type type, double hours)
    {
        var card = CardFactory.Create(Json(json));
        Assert.IsType(type, card);
        var need = Assert.IsType<HistoryNeed>(Assert.Single(card.Needs));
        Assert.Equal(hours, need.Hours);
        Assert.Contains("sensor.a", need.Entities);
    }

    [Fact]
    public void HistoryGraph_FetchesThermostatsWithAttributes()
    {
        var card = CardFactory.Create(Json("""{"type":"history-graph","entities":["climate.nest","sensor.h"],"hours_to_show":48}"""));
        var needs = card.Needs.Cast<HistoryNeed>().ToList();
        Assert.Equal(2, needs.Count);
        Assert.Equal(["sensor.h"], needs[0].Entities);
        Assert.False(needs[0].WithAttributes);
        Assert.Equal(["climate.nest"], needs[1].Entities);
        Assert.True(needs[1].WithAttributes);
        Assert.All(needs, n => Assert.Equal(48, n.Hours));
    }

    [Fact]
    public async Task ThermostatHistory_DrawsTemperatureLines_NotATimeline()
    {
        var (source, _) = await LoadAsync(null);
        var view = Dashboard.Parse(Json("""{"views":[{"cards":[{"type":"history-graph","entities":["climate.living_room"]}]}]}""")).Views[0];
        var data = await new DataCache(source).PrepareAsync(view, Now);
        var history = data.History("climate.living_room")!;
        Assert.All(history, p => Assert.NotNull(p.Number("current_temperature")));
        Assert.Contains(history, p => p.Text("hvac_action") == "heating");

        var shades = Chart.Shades(history, Now.AddHours(-24), Now, p => p.Text("hvac_action") == "heating" ? false : null);
        Assert.NotEmpty(shades);
        var current = Chart.Numeric(history, source.States.Get("climate.living_room"), Now.AddHours(-24), Now,
            p => p.Number("current_temperature"), s => s.GetNumber("current_temperature"));
        Assert.True(current.Count > 10);
    }

    [Fact]
    public void SensorCard_WithoutGraph_NeedsNothing() =>
        Assert.Empty(CardFactory.Create(Json("""{"type":"sensor","entity":"sensor.a"}""")).Needs);

    [Fact]
    public void WeatherCard_AsksForItsForecastType()
    {
        var card = Assert.IsType<WeatherForecastCard>(CardFactory.Create(Json("""{"type":"weather-forecast","entity":"weather.home","forecast_type":"hourly"}""")));
        Assert.Equal(new ForecastNeed("weather.home", "hourly"), Assert.Single(card.Needs));
        Assert.Empty(CardFactory.Create(Json("""{"type":"weather-forecast","entity":"weather.home","show_forecast":false}""")).Needs);
    }

    [Fact]
    public async Task DataCache_LoadsHistoryAndForecasts_ForTheView()
    {
        var (source, dashboard) = await LoadAsync("classic");
        var data = await new DataCache(source).PrepareAsync(dashboard.Views[0], Now);

        Assert.NotEmpty(data.History("sensor.house_power")!);
        Assert.NotEmpty(data.History("binary_sensor.back_door")!);
        Assert.Equal(24, data.Forecast("weather.home", "hourly")!.Count);
        Assert.Null(data.Forecast("weather.home", "daily")); // nobody asked for it
    }

    [Fact]
    public void ConditionNames_ReadNaturally()
    {
        Assert.Equal("Partly cloudy", WeatherForecastCard.Condition("partlycloudy"));
        Assert.Equal("Clear", WeatherForecastCard.Condition("clear-night"));
        Assert.Equal("Rainy", WeatherForecastCard.Condition("rainy"));
    }

    private static string TallStack(int cards, string title = "Network") =>
        "{\"type\":\"vertical-stack\",\"title\":\"" + title + "\",\"cards\":[" +
        string.Join(",", Enumerable.Range(0, cards).Select(i => "{\"type\":\"entity\",\"entity\":\"sensor.house_power\",\"name\":\"Card " + i + "\"}")) + "]}";

    [Theory]
    [InlineData("masonry")]
    [InlineData("sections")]
    public async Task TallStacks_BreakBetweenTheirCards_TitleStaysWithFirst(string viewType)
    {
        var (source, _) = await LoadAsync(null);
        var cards = $"[{TallStack(7)}]";
        var view = viewType == "sections" ? $$"""{"type":"sections","sections":[{"type":"grid","cards":{{cards}}}]}""" : $$"""{"cards":{{cards}}}""";
        var parsed = Dashboard.Parse(Json($$"""{"views":[{{view}}]}""")).Views[0];
        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);
        var ctx = new RenderContext(canvas, 1, source.States.Get, Now);
        const float page = 420;

        var arrangement = ViewLayout.Arrange(ctx, parsed, 340, page);

        Assert.DoesNotContain(arrangement.Cards, p => p.Card is VerticalStackCard); // broken up...
        Assert.Equal(8, arrangement.Cards.Count);                                     // ...into title + 7 cards
        Assert.True(arrangement.Pages >= 3);
        foreach (var (_, rect) in arrangement.Cards)
            Assert.Equal(Math.Floor(rect.Top / page + 0.0001), Math.Floor((rect.Bottom - 0.5) / page)); // nothing straddles
        var title = Assert.IsType<HeadingCard>(arrangement.Cards[0].Card);
        Assert.Equal(Math.Floor(arrangement.Cards[0].Rect.Top / page), Math.Floor(arrangement.Cards[1].Rect.Top / page));
    }

    [Fact]
    public async Task ShortStacks_StayWhole()
    {
        var (source, _) = await LoadAsync(null);
        var parsed = Dashboard.Parse(Json($$"""{"views":[{"cards":[{{TallStack(2)}}]}]}""")).Views[0];
        using var bitmap = new SKBitmap(10, 10);
        using var canvas = new SKCanvas(bitmap);
        var arrangement = ViewLayout.Arrange(new RenderContext(canvas, 1, source.States.Get, Now), parsed, 340, 800);
        Assert.IsType<VerticalStackCard>(Assert.Single(arrangement.Cards).Card);
    }

    [Fact]
    public async Task CachedHistory_FollowsLiveStateChanges_BetweenFetches()
    {
        var (source, _) = await LoadAsync(null);
        var view = Dashboard.Parse(Json("""{"views":[{"cards":[{"type":"custom:mini-graph-card","entities":["sensor.house_power"],"hours_to_show":0.1}]}]}""")).Views[0];
        var cache = new DataCache(source);
        var first = (await cache.PrepareAsync(view, Now)).History("sensor.house_power")!;

        // A new reading a minute later, well inside the 5-minute fetch interval.
        var reading = source.States.Get("sensor.house_power")! with { State = "2500", LastUpdated = Now.AddMinutes(1) };
        source.States.Set(reading);
        var second = (await cache.PrepareAsync(view, Now.AddMinutes(1))).History("sensor.house_power")!;

        Assert.Equal("2500", second[^1].State);
        Assert.Equal(Now.AddMinutes(1), second[^1].Time);
        // Old points fall out of the 6-minute window (bar the one the line enters from).
        Assert.True(second.Count(p => p.Time < Now.AddMinutes(1).AddHours(-0.1)) <= 1);
    }

    [Theory]
    [InlineData("""{"lower_bound":0}""", 0.0, false, null, false)]
    [InlineData("""{"lower_bound":"~10","upper_bound":100}""", 10.0, true, 100.0, false)]
    public void MiniGraphBounds_AreReadAsHaWritesThem(string json, double? lower, bool lowerSoft, double? upper, bool upperSoft) =>
        Assert.Equal(new Chart.Bounds(lower, lowerSoft, upper, upperSoft), Chart.Bounds.From(Json(json)));

    [Fact]
    public void NoBounds_MeansAutoRange() => Assert.Null(Chart.Bounds.From(Json("{}")));

    [Fact]
    public void EinkSnap_LeavesSixteenLevels()
    {
        using var bitmap = new SKBitmap(256, 1, SKColorType.Gray8, SKAlphaType.Opaque);
        var px = bitmap.GetPixelSpan();
        for (var i = 0; i < 256; i++) px[i] = (byte)i;
        DashboardRenderer.SnapToEinkGreys(bitmap);
        Assert.Equal(16, bitmap.GetPixelSpan().ToArray().Distinct().Count());
    }
}

internal static class TestExtensions
{
    public static float Measure(this RenderContext ctx, Card card, float width) => card.Measure(ctx, width);
}
