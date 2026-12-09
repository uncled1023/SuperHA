using System.Text.Json;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Cards;
using SuperHA.Render.Layout;

namespace SuperHA.Render.Tests;

/// <summary>The everyday set: clock, light, humidifier, media, plant, alarm, statistics, to-do, logbook, area, entity filter.</summary>
public class EverydayCardTests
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

    /// <summary>Draws one card on its own (after fetching what it needs) and returns its tap targets and height.</summary>
    private static async Task<(List<HitRegion> Hits, float Height)> DrawAsync(DemoSource source, string json, float width = 340)
    {
        var card = CardFactory.Create(Json(json));
        var view = View.Parse(Json($$"""{"cards":[{{json}}]}"""));
        var data = await new DataCache(source).PrepareAsync(view, Now);
        using var bitmap = new SKBitmap(800, 1400);
        using var canvas = new SKCanvas(bitmap);
        var ctx = new RenderContext(canvas, 1, source.States.Get, Now) { Data = data };
        var height = card.Measure(ctx, width);
        card.Draw(ctx, new SKRect(0, 0, width, height));
        return (ctx.Hits, height);
    }

    [Theory]
    [InlineData("""{"type":"clock"}""", typeof(ClockCard))]
    [InlineData("""{"type":"light","entity":"light.kitchen"}""", typeof(LightCard))]
    [InlineData("""{"type":"humidifier","entity":"humidifier.bedroom"}""", typeof(HumidifierCard))]
    [InlineData("""{"type":"media-control","entity":"media_player.living_room"}""", typeof(MediaControlCard))]
    [InlineData("""{"type":"plant-status","entity":"plant.monstera"}""", typeof(PlantStatusCard))]
    [InlineData("""{"type":"alarm-panel","entity":"alarm_control_panel.home"}""", typeof(AlarmPanelCard))]
    [InlineData("""{"type":"statistic","entity":"sensor.energy_today"}""", typeof(StatisticCard))]
    [InlineData("""{"type":"statistics-graph","entities":["sensor.energy_today"]}""", typeof(StatisticsGraphCard))]
    [InlineData("""{"type":"todo-list","entity":"todo.chores"}""", typeof(TodoListCard))]
    [InlineData("""{"type":"shopping-list"}""", typeof(TodoListCard))]
    [InlineData("""{"type":"logbook","entities":["light.kitchen"]}""", typeof(LogbookCard))]
    [InlineData("""{"type":"area","area":"kitchen"}""", typeof(AreaCard))]
    [InlineData("""{"type":"entity-filter","entities":["light.kitchen"],"state_filter":["on"]}""", typeof(EntityFilterCard))]
    public void EverydayCards_HaveNativeVersions(string json, Type expected) => Assert.IsType(expected, CardFactory.Create(Json(json)));

    [Theory]
    [InlineData(false, "portrait")]
    [InlineData(true, "landscape")]
    public async Task EverydayView_Renders_EveryPage(bool landscape, string name)
    {
        var source = await DemoAsync();
        var dashboard = Dashboard.Parse(await source.GetDashboardConfigAsync(null));
        var index = dashboard.Views.ToList().FindIndex(v => v.Path == "everyday");
        Assert.True(index >= 0);
        var device = landscape ? DeviceProfile.Nomad.Landscape() : DeviceProfile.Nomad;
        var data = await new DataCache(source).PrepareAsync(dashboard.Views[index], Now);
        var first = DashboardRenderer.RenderPng(device, dashboard, new RenderOptions(index, Now, "Demo", Data: data), source.States.Get);
        var dir = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "previews"));
        for (var page = 0; page < first.Result.PageCount; page++)
        {
            var (png, result) = DashboardRenderer.RenderPng(device, dashboard, new RenderOptions(index, Now, "Demo", Page: page, Data: data), source.States.Get);
            Assert.NotEmpty(result.Hits);
            await File.WriteAllBytesAsync(Path.Combine(dir.FullName, $"everyday-nomad-{name}{(page == 0 ? "" : $"-page{page + 1}")}.png"), png);
        }
        Assert.DoesNotContain(dashboard.Views[index].AllCards(), c => c is FallbackCard);
    }

    [Fact]
    public async Task Light_StepsBrightness_AndTogglesFromTheMiddle()
    {
        var source = await DemoAsync(); // kitchen: brightness 200 ≈ 78 %
        var (hits, _) = await DrawAsync(source, """{"type":"light","entity":"light.kitchen"}""");
        Assert.Contains(hits, h => h.Action == TapAction.Toggle && h.EntityId == "light.kitchen");
        var levels = hits.Where(h => h.Call?.Service == "turn_on").Select(h => (int)h.Call!.Data!["brightness_pct"]!).Order().ToList();
        Assert.Equal([70, 80], levels);
    }

    [Fact]
    public async Task Humidifier_StepsTarget_AndHasPower()
    {
        var source = await DemoAsync();
        var (hits, _) = await DrawAsync(source, """{"type":"humidifier","entity":"humidifier.bedroom"}""");
        var targets = hits.Where(h => h.Call?.Service == "set_humidity").Select(h => (double)h.Call!.Data!["humidity"]!).Order().ToList();
        Assert.Equal([44.0, 46.0], targets);
        Assert.Contains(hits, h => h.Action == TapAction.Toggle && h.EntityId == "humidifier.bedroom");
    }

    [Fact]
    public async Task MediaControl_HasTransport_AndFetchesArtwork()
    {
        var source = await DemoAsync();
        var card = CardFactory.Create(Json("""{"type":"media-control","entity":"media_player.living_room"}"""));
        Assert.Contains(card.NeedsFor(source.States.Get), n => n is ImageNeed);
        var (hits, _) = await DrawAsync(source, """{"type":"media-control","entity":"media_player.living_room"}""");
        var services = hits.Select(h => h.Call?.Service).ToList();
        Assert.Contains("media_play_pause", services);
        Assert.Contains("media_next_track", services);
        Assert.Contains("media_previous_track", services);
        Assert.Contains("turn_off", services);
    }

    [Fact]
    public void MediaPosition_MovesOn_WhilePlaying()
    {
        var updated = Now.AddSeconds(-30);
        var state = new EntityState
        {
            EntityId = "media_player.x",
            State = "playing",
            Attributes = new Dictionary<string, JsonElement>
            {
                ["media_position"] = JsonSerializer.SerializeToElement(100),
                ["media_duration"] = JsonSerializer.SerializeToElement(200),
                ["media_position_updated_at"] = JsonSerializer.SerializeToElement(updated.ToString("o")),
            },
        };
        Assert.Equal(130, MediaControlCard.Position(state, Now), 1);
        Assert.Equal(100, MediaControlCard.Position(state with { State = "paused" }, Now), 1);
    }

    [Fact]
    public async Task AlarmPanel_WithACode_OffersNoTapToDisarm()
    {
        var source = await DemoAsync(); // armed_home, code_format number
        var (hits, _) = await DrawAsync(source, """{"type":"alarm-panel","entity":"alarm_control_panel.home"}""");
        Assert.DoesNotContain(hits, h => h.Call?.Service == "alarm_disarm");

        var s = source.States.Get("alarm_control_panel.home")!;
        var attributes = new Dictionary<string, JsonElement>(s.Attributes);
        attributes.Remove("code_format");
        source.States.Set(s with { State = "disarmed", Attributes = attributes });
        (hits, _) = await DrawAsync(source, """{"type":"alarm-panel","entity":"alarm_control_panel.home","states":["arm_home","arm_night"]}""");
        Assert.Equal(["alarm_arm_home", "alarm_arm_night"], hits.Select(h => h.Call!.Service).ToList());
    }

    [Fact]
    public async Task TodoList_TickCompletesTheItem()
    {
        var source = await DemoAsync();
        var json = """{"type":"todo-list","entity":"todo.shopping_list"}""";
        var (hits, _) = await DrawAsync(source, json);
        var oatMilk = hits.Single(h => h.Call is { Service: "update_item" } c && (string?)c.Data!["item"] == "1");
        Assert.Equal("completed", (string?)oatMilk.Call!.Data!["status"]);

        await source.CallServiceAsync("todo", "update_item", "todo.shopping_list", oatMilk.Call.Data);
        Assert.Equal("2", source.States.Get("todo.shopping_list")!.State);
        (hits, _) = await DrawAsync(source, json);
        Assert.Equal("needs_action", (string?)hits.Single(h => (string?)h.Call!.Data!["item"] == "1").Call!.Data!["status"]);
    }

    [Fact]
    public async Task TodoList_HideCompleted_IsShorter()
    {
        var source = await DemoAsync();
        var (all, tall) = await DrawAsync(source, """{"type":"todo-list","entity":"todo.shopping_list"}""");
        var (open, shorter) = await DrawAsync(source, """{"type":"todo-list","entity":"todo.shopping_list","hide_completed":true}""");
        Assert.True(shorter < tall);
        Assert.Equal(3, open.Count);
        Assert.Equal(5, all.Count);
    }

    [Theory]
    [InlineData("2026-12-08", "2026-12-08T09:00:00", "Due Today")]
    [InlineData("2026-12-09", "2026-12-08T09:00:00", "Due Tomorrow")]
    [InlineData("2026-12-07", "2026-12-08T09:00:00", "Overdue · Yesterday")]
    public void TodoDue_ReadsLikeHa(string due, string now, string expected) =>
        Assert.Equal(expected, TodoListCard.DueText(due, new DateTimeOffset(DateTime.Parse(now), TimeSpan.Zero)));

    [Fact]
    public async Task EntityFilter_ShowsOnlyMatches_AndCanHideWhenEmpty()
    {
        var source = await DemoAsync(); // kitchen and hallway on, living room off, porch unavailable
        var (hits, _) = await DrawAsync(source, """{"type":"entity-filter","entities":["light.kitchen","light.living_room","light.hallway","light.porch"],"state_filter":["on"]}""");
        Assert.Equal(["light.hallway", "light.kitchen"], hits.Select(h => h.EntityId).Order().ToList());

        var (_, height) = await DrawAsync(source, """{"type":"entity-filter","entities":["light.living_room"],"state_filter":["on"],"show_empty":false}""");
        Assert.Equal(0, height);
    }

    [Theory]
    [InlineData("""{"value": 20, "operator": ">"}""", "21.46", true)]
    [InlineData("""{"value": 20, "operator": "<="}""", "21.46", false)]
    [InlineData("""{"value": ["on", "open"], "operator": "in"}""", "open", true)]
    [InlineData("""{"value": "^arm", "operator": "regex"}""", "armed_home", true)]
    [InlineData("\"on\"", "off", false)]
    public void StateFilter_Operators(string filter, string state, bool expected) =>
        Assert.Equal(expected, EntityFilterCard.FilterMatches(new EntityState { EntityId = "sensor.x", State = state }, Json(filter)));

    [Fact]
    public async Task Area_GroupButtons_TurnOffWhatIsOn()
    {
        var source = await DemoAsync();
        var (hits, _) = await DrawAsync(source, """{"type":"area","area":"living_room"}""");
        // Living room light is off and the coffee machine switch too: both buttons turn things on.
        Assert.Contains(hits, h => h.Call is { Domain: "light", Service: "turn_on", EntityId: "light.living_room" });
        Assert.Contains(hits, h => h.Call is { Domain: "switch", Service: "turn_on", EntityId: "switch.coffee_machine" });

        (hits, _) = await DrawAsync(source, """{"type":"area","area":"Hallway"}""");
        Assert.Contains(hits, h => h.Call is { Domain: "light", Service: "turn_off", EntityId: "light.hallway" });
    }

    [Fact]
    public async Task DemoSource_TurnsOffSeveralEntitiesAtOnce()
    {
        var source = await DemoAsync();
        await source.CallServiceAsync("light", "turn_off", "light.kitchen,light.hallway");
        Assert.Equal("off", source.States.Get("light.kitchen")!.State);
        Assert.Equal("off", source.States.Get("light.hallway")!.State);
    }

    [Fact]
    public async Task Logbook_ListsChanges_InHaWords()
    {
        var source = await DemoAsync();
        var (_, height) = await DrawAsync(source, """{"type":"logbook","entities":["light.kitchen","binary_sensor.back_door"],"hours_to_show":24}""");
        Assert.True(height > 100);

        var door = source.States.Get("binary_sensor.back_door");
        Assert.Equal("opened", LogbookCard.Message(new LogbookEntry(Now, "binary_sensor.back_door", null, "on", null), door));
        Assert.Equal("turned off", LogbookCard.Message(new LogbookEntry(Now, "light.kitchen", null, "off", null), null));
        Assert.Equal("left home", LogbookCard.Message(new LogbookEntry(Now, "person.sam", null, "not_home", null), null));
        Assert.Equal("Doorbell rang", LogbookCard.Message(new LogbookEntry(Now, null, "Doorbell", null, "Doorbell rang"), null));
    }

    [Theory]
    [InlineData("""{}""", "This month")]
    [InlineData("""{"period":{"calendar":{"period":"day","offset":-1}}}""", "Yesterday")]
    [InlineData("""{"period":{"calendar":{"period":"week"}}}""", "This week")]
    [InlineData("""{"period":{"rolling_window":{"duration":{"days":7}}}}""", "Last 7 days")]
    public void Statistic_PeriodLabel(string config, string expected) => Assert.Equal(expected, StatisticCard.PeriodLabel(Json(config)));

    [Fact]
    public async Task Statistics_LoadForStatisticAndGraphCards()
    {
        var source = await DemoAsync();
        var view = View.Parse(Json("""
            {"cards":[{"type":"statistic","entity":"sensor.energy_today"},
                      {"type":"statistics-graph","entities":["sensor.living_room_temperature"],"days_to_show":7}]}
            """));
        var data = await new DataCache(source).PrepareAsync(view, Now);
        Assert.True(data.TryStatistic(new StatisticValueNeed("sensor.energy_today", """{"calendar":{"period":"month"}}""", "change"), out var value));
        Assert.NotNull(value?.Change);
        var need = view.AllCards().SelectMany(c => c.Needs).OfType<StatisticsNeed>().Single();
        Assert.Equal("hour", need.Period);
        var rows = data.Statistics(need, "sensor.living_room_temperature");
        Assert.NotNull(rows);
        Assert.All(rows!, r => Assert.True(r.Min <= r.Mean && r.Mean <= r.Max));
    }

    [Fact]
    public void Parsers_ReadHaReplies()
    {
        var rows = StatisticRow.Parse(Json("""{"sensor.t":[{"start":1765180800000,"end":1765184400000,"mean":21.5,"min":20.1,"max":22.0}]}"""));
        Assert.Equal(21.5, rows["sensor.t"][0].Mean);
        Assert.Null(rows["sensor.t"][0].Change);

        var items = TodoItem.ParseList(Json("""{"items":[{"uid":"a","summary":"Milk","status":"needs_action"},{"uid":"b","summary":"Eggs","status":"completed","due":"2026-12-09"}]}"""));
        Assert.Equal([false, true], items.Select(i => i.Completed).ToList());

        var log = LogbookEntry.Parse(Json("""[{"when":1765180800.5,"entity_id":"light.a","state":"on"},{"when":1765184400.0,"entity_id":"light.a","state":"off"}]"""));
        Assert.Equal("off", log[0].State); // newest first

        var registry = AreaRegistry.Parse(
            Json("""[{"area_id":"kitchen","name":"Kitchen","icon":"mdi:stove","temperature_entity_id":"sensor.k"}]"""),
            Json("""{"entities":[{"ei":"light.k","di":"d1"},{"ei":"sensor.k","ai":"kitchen"},{"ei":"sensor.diag","ai":"kitchen","ec":1},{"ei":"light.hidden","ai":"kitchen","hb":true}]}"""),
            Json("""[{"id":"d1","area_id":"kitchen"}]"""));
        Assert.Equal(["light.k", "sensor.k"], registry.EntitiesIn("kitchen").ToList());
        Assert.Equal("sensor.k", registry.Find("kitchen")!.TemperatureEntity);
    }

    [Fact]
    public void Clock_ReadsItsTimeFormat()
    {
        Assert.True(ClockCard.Uses24Hours("24"));
        Assert.False(ClockCard.Uses24Hours("12"));
        var noon = new DateTimeOffset(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        Assert.Equal(12, ClockCard.LocalTime(noon, "UTC").Hour);
        Assert.Equal(noon.LocalDateTime, ClockCard.LocalTime(noon, "No/Such_Zone"));
    }
}
