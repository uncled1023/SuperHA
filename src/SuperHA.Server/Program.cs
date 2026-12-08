using SuperHA.Core.HomeAssistant;
using SuperHA.Render;
using SuperHA.Render.Layout;
using SuperHA.Server;

var builder = WebApplication.CreateBuilder(args);

// Where the data comes from:
//   SUPERVISOR_TOKEN set  → running as a Home Assistant add-on; talk to Core through the Supervisor.
//   HA_URL + HA_TOKEN set → any HA on the network (handy while developing against a real instance).
//   neither               → demo dashboards from ./demo.
builder.Services.AddSingleton<IDashboardSource>(_ =>
{
    var supervisorToken = Environment.GetEnvironmentVariable("SUPERVISOR_TOKEN");
    if (!string.IsNullOrEmpty(supervisorToken)) return HaConnection.ForSupervisor(supervisorToken);

    var url = Environment.GetEnvironmentVariable("HA_URL");
    var token = Environment.GetEnvironmentVariable("HA_TOKEN");
    if (!string.IsNullOrEmpty(url) && !string.IsNullOrEmpty(token))
        return new HaConnection(HaWebSocketClient.WebSocketUri(new Uri(url)), token);

    var demo = Environment.GetEnvironmentVariable("SUPERHA_DEMO_DIR") ?? Path.Combine(AppContext.BaseDirectory, "demo");
    return new DemoSource(demo);
});
builder.Services.AddSingleton<PreviewHub>();
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);

var app = builder.Build();
var source = app.Services.GetRequiredService<IDashboardSource>();
var hub = app.Services.GetRequiredService<PreviewHub>();
await source.StartAsync();
app.Logger.LogInformation("SuperHA data source: {Source}", source.GetType().Name);

app.UseDefaultFiles();
app.UseStaticFiles();

// All URLs are relative: under HA ingress the page lives at /api/hassio_ingress/<token>/.

app.MapGet("/api/status", () => new { source.Status.Connected, source.Status.Message, hub.Version, hub.DashboardVersion });

app.MapGet("/api/dashboards", async (CancellationToken ct) =>
{
    if (!source.Status.Connected) return Results.Json(Array.Empty<object>());
    var list = await source.GetDashboardsAsync(ct);
    return Results.Json(list.Select(d => new { urlPath = d.UrlPath ?? "", d.Title }));
});

app.MapGet("/api/views", async (string? dashboard, CancellationToken ct) =>
{
    try
    {
        var parsed = Dashboard.Parse(await source.GetDashboardConfigAsync(NullIfEmpty(dashboard), ct));
        return Results.Json(parsed.Views.Select((v, i) => new { index = i, title = v.Title ?? v.Path ?? $"View {i + 1}" }));
    }
    catch (Exception ex) when (ex is DashboardNotFoundException or InvalidOperationException or HaProtocolException)
    {
        return Results.Json(Array.Empty<object>());
    }
});

app.MapGet("/render.png", async (string? dashboard, int? view, string? device, string? orientation, bool? eink, CancellationToken ct) =>
{
    var profile = Profile(device, orientation);
    var png = await RenderAsync(profile, dashboard, view ?? 0, eink ?? true, ct);
    return Results.File(png.Png, "image/png");
});

// Clicking the preview toggles things for real, exactly as tapping the tablet would.
app.MapPost("/api/tap", async (TapRequest tap, CancellationToken ct) =>
{
    var result = (await RenderAsync(Profile(tap.Device, tap.Orientation), tap.Dashboard, tap.View, false, ct)).Result;
    var hit = result?.Hits.LastOrDefault(h => h.Rect.Contains(tap.X, tap.Y));
    if (hit is null) return Results.Json(new { tapped = (string?)null });
    if (hit.Action == TapAction.Toggle) await source.CallServiceAsync("homeassistant", "toggle", hit.EntityId, ct);
    return Results.Json(new { tapped = hit.EntityId });
});

// Server-sent events: one message per (throttled) change, so the page reloads the image.
app.MapGet("/events", async (HttpContext http, CancellationToken ct) =>
{
    http.Response.Headers.ContentType = "text/event-stream";
    http.Response.Headers.CacheControl = "no-cache";
    http.Response.Headers["X-Accel-Buffering"] = "no";
    await http.Response.WriteAsync($"data: {hub.Version}\n\n", ct);
    await http.Response.Body.FlushAsync(ct);
    while (!ct.IsCancellationRequested)
    {
        var change = hub.NextChange;
        var finished = await Task.WhenAny(change, Task.Delay(TimeSpan.FromSeconds(25), ct));
        // A comment line every 25 s keeps proxies (HA ingress) from closing an idle stream.
        await http.Response.WriteAsync(finished == change ? $"data: {hub.Version}\n\n" : ": keep-alive\n\n", ct);
        await http.Response.Body.FlushAsync(ct);
    }
});

app.Run();

async Task<(byte[] Png, RenderResult? Result)> RenderAsync(DeviceProfile profile, string? dashboard, int view, bool eink, CancellationToken ct)
{
    var status = source.Status;
    if (!status.Connected && source.States.Count == 0)
        return (DashboardRenderer.RenderMessagePng(profile, "Waiting for Home Assistant", status.Message), null);
    try
    {
        var parsed = Dashboard.Parse(await source.GetDashboardConfigAsync(NullIfEmpty(dashboard), ct));
        var options = new RenderOptions(view, DateTimeOffset.Now, status.Connected ? null : "Offline");
        var (png, result) = DashboardRenderer.RenderPng(profile, parsed, options, source.States.Get, eink);
        return (png, result);
    }
    catch (Exception ex) when (ex is DashboardNotFoundException or InvalidOperationException or HaProtocolException)
    {
        return (DashboardRenderer.RenderMessagePng(profile, "Can't show this dashboard", ex.Message), null);
    }
}

static DeviceProfile Profile(string? device, string? orientation)
{
    var profile = DeviceProfile.Find(device);
    return orientation == "landscape" ? profile.Landscape() : profile;
}

static string? NullIfEmpty(string? s) => string.IsNullOrEmpty(s) ? null : s;

internal sealed record TapRequest(string? Dashboard, int View, string? Device, string? Orientation, float X, float Y);
