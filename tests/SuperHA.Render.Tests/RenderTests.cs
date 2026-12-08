using System.Text.Json;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Cards;
using SuperHA.Render.Layout;

namespace SuperHA.Render.Tests;

public class RenderTests
{
    private static readonly string DemoDir = Path.Combine(AppContext.BaseDirectory, "demo");
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 14, 5, 0, TimeSpan.Zero);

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

        var (png, result) = DashboardRenderer.RenderPng(device, dashboard, new RenderOptions(0, Now, "Demo"), source.States.Get);

        using var decoded = SKBitmap.Decode(png);
        Assert.Equal(device.Width, decoded.Width);
        Assert.Equal(device.Height, decoded.Height);
        Assert.NotEmpty(result.Hits);
        Assert.All(result.Hits, h => Assert.True(h.Rect.Right <= device.Width + 1 && h.Rect.Bottom <= device.Height + 1));

        // Kept next to the test binaries so the output can be looked at by eye.
        var dir = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "previews"));
        await File.WriteAllBytesAsync(Path.Combine(dir.FullName, $"{urlPath ?? "default"}-{deviceId}-{(landscape ? "landscape" : "portrait")}.png"), png);
    }

    [Fact]
    public async Task TogglesAreTappable_SensorsAreNot()
    {
        var (source, dashboard) = await LoadAsync(null);
        var (_, result) = DashboardRenderer.RenderPng(DeviceProfile.Nomad, dashboard, new RenderOptions(0, Now), source.States.Get);

        Assert.Contains(result.Hits, h => h.EntityId == "light.kitchen" && h.Action == TapAction.Toggle);
        Assert.Contains(result.Hits, h => h.EntityId == "switch.coffee_machine");
        Assert.DoesNotContain(result.Hits, h => h.EntityId == "sensor.living_room_temperature");
    }

    [Fact]
    public async Task StrategyView_ShowsMessage_InsteadOfCrashing()
    {
        var (source, dashboard) = await LoadAsync("classic");
        var (png, result) = DashboardRenderer.RenderPng(DeviceProfile.Nomad, dashboard, new RenderOptions(1, Now), source.States.Get);
        Assert.NotEmpty(png);
        Assert.Empty(result.Hits);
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
