using System.Text.Json;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Cards;
using SuperHA.Render.Layout;

namespace SuperHA.Render.Tests;

/// <summary>The rest of the energy cards: solar, gas, water and device graphs, the sources table and the gauges.</summary>
public class EnergyMoreTests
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

    [Theory]
    [InlineData("energy-solar-graph", typeof(EnergySolarGraphCard))]
    [InlineData("energy-gas-graph", typeof(EnergyGasGraphCard))]
    [InlineData("energy-water-graph", typeof(EnergyWaterGraphCard))]
    [InlineData("energy-devices-graph", typeof(EnergyDevicesGraphCard))]
    [InlineData("energy-devices-detail-graph", typeof(EnergyDevicesDetailCard))]
    [InlineData("energy-sources-table", typeof(EnergySourcesTableCard))]
    [InlineData("energy-self-sufficiency-gauge", typeof(EnergyGaugeCard))]
    [InlineData("energy-solar-consumed-gauge", typeof(EnergyGaugeCard))]
    [InlineData("energy-carbon-consumed-gauge", typeof(EnergyGaugeCard))]
    [InlineData("energy-grid-neutrality-gauge", typeof(EnergyGaugeCard))]
    public void EnergyCards_HaveNativeVersions(string type, Type expected) =>
        Assert.IsType(expected, CardFactory.Create(Json($$"""{"type":"{{type}}"}""")));

    [Theory]
    [InlineData(false, "portrait")]
    [InlineData(true, "landscape")]
    public async Task EnergyView_Renders_EveryPage(bool landscape, string name)
    {
        var source = await DemoAsync();
        var dashboard = Dashboard.Parse(await source.GetDashboardConfigAsync(null));
        var index = dashboard.Views.ToList().FindIndex(v => v.Path == "energy");
        Assert.True(index >= 0);
        Assert.DoesNotContain(dashboard.Views[index].AllCards(), c => c is FallbackCard);
        var device = landscape ? DeviceProfile.Nomad.Landscape() : DeviceProfile.Nomad;
        var data = await new DataCache(source).PrepareAsync(dashboard.Views[index], Now);
        var first = DashboardRenderer.RenderPng(device, dashboard, new RenderOptions(index, Now, "Demo", Data: data), source.States.Get);
        var dir = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "previews"));
        for (var page = 0; page < first.Result.PageCount; page++)
        {
            var (png, _) = DashboardRenderer.RenderPng(device, dashboard, new RenderOptions(index, Now, "Demo", Page: page, Data: data), source.States.Get);
            await File.WriteAllBytesAsync(Path.Combine(dir.FullName, $"energy-nomad-{name}{(page == 0 ? "" : $"-page{page + 1}")}.png"), png);
        }
    }

    [Fact]
    public void Prefs_ReadGasWaterCostsAndForecasts_AndHaMadeCostsFillTheGaps()
    {
        var prefs = EnergyPrefs.Parse(Json("""
            {"energy_sources":[
              {"type":"grid","flow_from":[{"stat_energy_from":"sensor.in","stat_cost":"sensor.in_cost"}],"flow_to":[{"stat_energy_to":"sensor.out"}]},
              {"type":"solar","stat_energy_from":"sensor.pv","config_entry_solar_forecast":["abc"]},
              {"type":"gas","stat_energy_from":"sensor.gas","stat_cost":null},
              {"type":"water","stat_energy_from":"sensor.water"}]}
            """));
        Assert.Equal(["sensor.gas"], prefs.Gas);
        Assert.Equal(["sensor.water"], prefs.Water);
        Assert.Equal(["abc"], prefs.SolarForecasts);
        Assert.Equal("sensor.in_cost", prefs.CostStats["sensor.in"]);

        var costs = prefs.ResolveCosts(Json("""{"cost_sensors":{"sensor.in":"sensor.ignored","sensor.out":"sensor.out_compensation","sensor.gas":"sensor.gas_cost"}}"""));
        Assert.Equal("sensor.in_cost", costs["sensor.in"]); // the one set in the settings wins
        Assert.Equal("sensor.out_compensation", costs["sensor.out"]);
        Assert.Equal("sensor.gas_cost", costs["sensor.gas"]);
        Assert.False(prefs.IsEmpty);
        Assert.False(EnergyPrefs.Parse(Json("""{"energy_sources":[{"type":"gas","stat_energy_from":"g"}]}""")).IsEmpty);
    }

    [Fact]
    public async Task DemoEnergy_HasCostsCurrencyFossilShareAndForecast()
    {
        var source = await DemoAsync();
        var view = View.Parse(Json("""{"cards":[{"type":"energy-sources-table"}]}"""));
        var energy = (await new DataCache(source).PrepareAsync(view, Now)).Energy!;
        var day = energy.Day!;
        Assert.Equal("EUR", energy.Currency);
        Assert.Equal(day.FromGrid * 0.31, energy.CostOf("sensor.grid_import")!.Value, 1);
        Assert.NotNull(energy.CostOf("sensor.gas_meter"));
        Assert.Null(energy.CostOf("sensor.solar_production"));
        Assert.NotNull(energy.FossilHours);
        Assert.InRange(energy.FossilHours!.Sum(), 0.01, day.FromGrid);
        Assert.NotNull(energy.SolarForecast);
        Assert.True(day.TotalOf("sensor.water_meter") > 0);
    }

    private static EnergyState State(double fromGrid, double toGrid, double solar, double[]? fossil = null, bool hasSolar = true, bool hasReturn = true)
    {
        var today = DateTime.Today;
        var hours = Enumerable.Range(0, 24).Select(h => h == 12
            ? new EnergyHour(new DateTimeOffset(today.AddHours(h)), fromGrid, toGrid, solar, 0, 0)
            : new EnergyHour(new DateTimeOffset(today.AddHours(h)), 0, 0, 0, 0, 0)).ToList();
        return new EnergyState(EnergyPrefs.Parse(Json("{}")), new EnergyDay(today, hours, [], hasSolar, false, hasReturn), Now) { FossilHours = fossil };
    }

    [Fact]
    public void Gauges_ComputeLikeHa()
    {
        // 6 kWh from the grid, 4 of solar of which 1 went back: the home used 9.
        var energy = State(6, 1, 4, fossil: [.. Enumerable.Repeat(0.0, 23), 3.0]);

        var self = EnergyGaugeCard.Read("energy-self-sufficiency-gauge", energy).Reading!;
        Assert.Equal(1 - 6.0 / 9, self.Fraction, 3);
        Assert.Equal("33 %", self.Value);

        Assert.Equal(0.75, EnergyGaugeCard.Read("energy-solar-consumed-gauge", energy).Reading!.Fraction, 3);
        Assert.Equal(1 - 3.0 / 9, EnergyGaugeCard.Read("energy-carbon-consumed-gauge", energy).Reading!.Fraction, 3);

        var neutral = EnergyGaugeCard.Read("energy-grid-neutrality-gauge", energy).Reading!;
        Assert.True(neutral.FromMiddle);
        Assert.True(neutral.Fraction < 0.5);
        Assert.Equal("Net taken from the grid", neutral.Caption);
        Assert.Equal("5 kWh", neutral.Value);
    }

    [Fact]
    public void Gauges_SayWhyTheyCantShow()
    {
        var gridOnly = State(5, 0, 0, hasSolar: false, hasReturn: false);
        Assert.Equal("No solar set up", EnergyGaugeCard.Read("energy-solar-consumed-gauge", gridOnly).Why);
        Assert.Equal("Needs the CO2 Signal integration", EnergyGaugeCard.Read("energy-carbon-consumed-gauge", gridOnly).Why);
        Assert.Equal(0, EnergyGaugeCard.Read("energy-self-sufficiency-gauge", gridOnly).Reading!.Fraction, 3);
    }

    [Theory]
    [InlineData(1.234, "USD", "$1.23")]
    [InlineData(-0.5, "EUR", "−€0.50")]
    [InlineData(12, "SEK", "12.00 SEK")]
    public void Money_UsesTheCurrencySymbol(double value, string currency, string expected)
    {
        var culture = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        try { Assert.Equal(expected, EnergyChart.Money(value, currency)); }
        finally { System.Globalization.CultureInfo.CurrentCulture = culture; }
    }

    [Fact]
    public void SolarForecast_SumsEntries_ForToday()
    {
        var today = DateTime.Today;
        string At(int h) => new DateTimeOffset(today.AddHours(h)).ToString("yyyy-MM-ddTHH:mm:sszzz");
        var tomorrow = new DateTimeOffset(today.AddDays(1).AddHours(10)).ToString("yyyy-MM-ddTHH:mm:sszzz");
        var json = Json(
            "{\"a\":{\"wh_hours\":{\"" + At(10) + "\":1000,\"" + At(11) + "\":1500}}," +
            "\"b\":{\"wh_hours\":{\"" + At(10) + "\":500,\"" + tomorrow + "\":9000}}," +
            "\"c\":{\"wh_hours\":{\"" + At(12) + "\":7000}}}");
        var hours = DataCache.SolarForecastHours(json, ["a", "b"], today)!;
        Assert.Equal(1.5, hours[10], 3);
        Assert.Equal(1.5, hours[11], 3);
        Assert.Equal(0, hours[12], 3); // entry c isn't one of this home's forecasts
        Assert.Null(DataCache.SolarForecastHours(json, ["nope"], today));
    }

    [Fact]
    public void HourlyCards_ForASourceThatIsntSetUp_AreShort()
    {
        var gridOnly = State(5, 0, 0, hasSolar: false, hasReturn: false);
        var data = new RenderData(new Dictionary<string, IReadOnlyList<CalendarEvent>>(), energy: gridOnly);
        using var bitmap = new SkiaSharp.SKBitmap(400, 800);
        using var canvas = new SkiaSharp.SKCanvas(bitmap);
        var ctx = new RenderContext(canvas, 1, _ => null, Now) { Data = data };
        var gas = CardFactory.Create(Json("""{"type":"energy-gas-graph","title":"Gas"}"""));
        var usage = CardFactory.Create(Json("""{"type":"energy-usage-graph","title":"Usage"}"""));
        Assert.True(gas.Measure(ctx, 340) < usage.Measure(ctx, 340) / 2);
        gas.Draw(ctx, new SkiaSharp.SKRect(0, 0, 340, gas.Measure(ctx, 340)));
    }
}
