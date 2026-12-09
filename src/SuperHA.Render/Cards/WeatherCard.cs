using System.Globalization;
using System.Text.Json;
using SkiaSharp;
using SuperHA.Core.HomeAssistant;
using SuperHA.Render.Icons;

namespace SuperHA.Render.Cards;

/// <summary>
/// <c>type: weather-forecast</c>: the weather now (icon, temperature, condition, humidity, wind)
/// and a row of forecast columns, daily or hourly (<c>forecast_type</c>). Honours
/// <c>show_current</c>, <c>show_forecast</c> and <c>name</c>.
/// </summary>
public sealed class WeatherForecastCard(JsonElement config) : Card(config)
{
    private const float CurrentHeight = 112, ForecastHeight = 118;

    private string? Entity => Config.Str("entity");
    private string ForecastType => Config.Str("forecast_type") is "hourly" or "twice_daily" ? Config.Str("forecast_type")! : "daily";
    private bool ShowCurrent => Config.Bool("show_current") ?? true;
    private bool ShowForecast => Config.Bool("show_forecast") ?? true;

    public override IEnumerable<DataNeed> Needs => Entity is { } e && ShowForecast ? [new ForecastNeed(e, ForecastType)] : [];

    public override float Measure(RenderContext ctx, float width) =>
        ctx.Theme.Pad * 2 + (ShowCurrent ? CurrentHeight : 0) + (ShowForecast ? ForecastHeight : 0)
        - (ShowCurrent && ShowForecast ? 0 : 8);

    public override void Draw(RenderContext ctx, SKRect rect)
    {
        var t = ctx.Theme;
        ctx.CardFrame(rect);
        var state = ctx.State(Entity);
        var left = rect.Left + t.Pad;
        var right = rect.Right - t.Pad;
        var y = rect.Top + t.Pad;
        if (state is null)
        {
            ctx.TextMiddle(Entity is null ? "No weather entity" : "not found", left, y + 20, 16, Weight.Regular, t.Rule);
            return;
        }

        var unit = state.GetString("temperature_unit") ?? "°";
        if (ShowCurrent)
        {
            ctx.Icon("mdi:" + EntityIcons.Weather(state.State), left + 32, y + 40, 64);
            var temperature = state.GetNumber("temperature") is { } temp ? StateFormatter.Number(temp) + Degree(unit) : "—";
            var textLeft = left + 80;
            ctx.Text(temperature, textLeft, y + 46, 42, Weight.Bold);
            ctx.TextMiddle(Condition(state.State), textLeft, y + 70, 16, Weight.Medium, maxWidth: right - textLeft - 110);
            ctx.TextMiddle(Config.Str("name") ?? state.FriendlyName, textLeft, y + 91, 13, Weight.Regular, t.Soft, maxWidth: right - textLeft - 110);

            // Humidity and wind, right-aligned.
            var detailY = y + 30;
            if (state.GetNumber("humidity") is { } humidity)
            {
                Detail(ctx, right, detailY, "mdi:water-percent", StateFormatter.Number(humidity) + " %");
                detailY += 28;
            }
            if (state.GetNumber("wind_speed") is { } wind)
                Detail(ctx, right, detailY, "mdi:weather-windy", $"{StateFormatter.Number(wind)} {state.GetString("wind_speed_unit") ?? ""}".Trim());
            y += CurrentHeight;
        }

        if (!ShowForecast) return;
        if (ShowCurrent) ctx.Line(left, y - 4, right, y - 4, t.Rule, 1);
        var forecast = ctx.Data.Forecast(Entity!, ForecastType);
        if (forecast is null)
        {
            ctx.TextMiddle("Loading forecast…", left, y + 40, 15, Weight.Regular, t.Soft);
            return;
        }

        var items = forecast.Where(f => ForecastType == "daily" ? f.Time.LocalDateTime.Date >= ctx.Now.LocalDateTime.Date : f.Time > ctx.Now.AddHours(-1)).ToList();
        var columns = Math.Clamp((int)((right - left) / 72), 3, 7);
        var colWidth = (right - left) / columns;
        for (var i = 0; i < Math.Min(columns, items.Count); i++)
        {
            var f = items[i];
            var cx = left + colWidth * (i + 0.5f);
            ctx.TextMiddle(Label(f, ctx.Now), cx, y + 14, 14, Weight.Medium, t.Soft, SKTextAlign.Center, colWidth - 4);
            ctx.Icon("mdi:" + EntityIcons.Weather(f.Condition), cx, y + 46, 34);
            if (f.Temperature is { } high)
                ctx.TextMiddle(StateFormatter.Number(Math.Round(high) + 0.0) + "°", cx, y + 80, 17, Weight.Bold, align: SKTextAlign.Center);
            if (f.TemperatureLow is { } low)
                ctx.TextMiddle(StateFormatter.Number(Math.Round(low) + 0.0) + "°", cx, y + 100, 14, Weight.Regular, t.Soft, SKTextAlign.Center);
            else if (f.PrecipitationProbability is { } rain && rain > 0)
                ctx.TextMiddle(StateFormatter.Number(rain) + " %", cx, y + 100, 13, Weight.Regular, t.Soft, SKTextAlign.Center);
        }
    }

    private static string Degree(string unit) => unit.StartsWith('°') ? "°" : " " + unit;

    private static void Detail(RenderContext ctx, float right, float cy, string icon, string text)
    {
        ctx.TextMiddle(text, right, cy, 15, Weight.Medium, align: SKTextAlign.Right);
        ctx.Icon(icon, right - ctx.Measure(text, 15, Weight.Medium) - 14, cy, 20, ctx.Theme.Soft);
    }

    private string Label(ForecastItem f, DateTimeOffset now)
    {
        var local = f.Time.LocalDateTime;
        if (ForecastType == "hourly") return local.ToString("t", CultureInfo.CurrentCulture);
        var day = local.Date == now.LocalDateTime.Date ? "Today" : local.ToString("ddd", CultureInfo.CurrentCulture);
        return ForecastType == "twice_daily" ? $"{day} {(local.Hour < 12 ? "am" : "pm")}" : day;
    }

    /// <summary>HA's condition ids in words.</summary>
    public static string Condition(string condition) => condition switch
    {
        "clear-night" => "Clear",
        "partlycloudy" => "Partly cloudy",
        "snowy-rainy" => "Sleet",
        "lightning" => "Lightning",
        "lightning-rainy" => "Thunderstorms",
        "windy-variant" => "Windy",
        "exceptional" => "Exceptional",
        "pouring" => "Heavy rain",
        _ => StateFormatter.Titleize(condition),
    };
}
