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
builder.Services.AddSingleton<DashboardToggle>();
builder.Services.AddSingleton(sp => new DataCache(sp.GetRequiredService<IDashboardSource>()));
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);

var app = builder.Build();
var source = app.Services.GetRequiredService<IDashboardSource>();
var hub = app.Services.GetRequiredService<PreviewHub>();
var toggle = app.Services.GetRequiredService<DashboardToggle>();
var dataCache = app.Services.GetRequiredService<DataCache>();
// Calendars change state as events start and end, weather entities as forecasts update: re-read then.
source.States.Changed += id => { if (DataCache.Affects(id)) dataCache.Invalidate(id); };
// Each time the link to HA comes up, move an installed dashboard toggle to this add-on's version.
source.StatusChanged += () => { if (source.Status.Connected) _ = toggle.SyncAsync(CancellationToken.None); };
await source.StartAsync();
app.Logger.LogInformation("SuperHA {Version}, data source: {Source}", DashboardToggle.Version ?? "dev", source.GetType().Name);

app.UseDefaultFiles();
app.UseStaticFiles();

// All URLs are relative: under HA ingress the page lives at /api/hassio_ingress/<token>/.

app.MapGet("/api/status", () => new { source.Status.Connected, source.Status.Message, hub.Version, hub.DashboardVersion });

// The e-ink toggle on HA's own dashboard pages (a dashboard resource that loads frontend/superha-eink.js).
app.MapGet("/api/toggle", async (CancellationToken ct) => await ToggleStateAsync(ct));
app.MapPost("/api/toggle/{action}", async (string action, CancellationToken ct) =>
{
    try
    {
        if (action == "enable") await toggle.EnableAsync(ct);
        else if (action == "disable") await toggle.DisableAsync(ct);
        else return Results.NotFound();
        return Results.Json(await ToggleStateAsync(ct));
    }
    catch (Exception ex) when (ex is HaProtocolException or InvalidOperationException or NotSupportedException)
    {
        // e.g. dashboards in YAML mode, where resources can't be changed from the UI
        return Results.BadRequest(ex.Message);
    }
});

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

// view is a view path or index, as in HA's URLs (/lovelace/<view>).
// page is clamped; the page drawn and the page count come back in X-SuperHA-Page / X-SuperHA-Pages.
app.MapGet("/render.png", async (HttpContext http, string? dashboard, string? view, int? page, string? device, string? orientation,
    bool? eink, CancellationToken ct) =>
{
    var profile = Profile(device, orientation);
    var (png, result) = await RenderAsync(profile, dashboard, view, page ?? 0, eink ?? true, ct);
    http.Response.Headers["X-SuperHA-Page"] = (result?.Page ?? 0).ToString();
    http.Response.Headers["X-SuperHA-Pages"] = (result?.PageCount ?? 1).ToString();
    http.Response.Headers.CacheControl = "no-store";
    return Results.File(png, "image/png");
});

// Clicking the preview toggles things for real, exactly as tapping the tablet would.
app.MapPost("/api/tap", async (TapRequest tap, CancellationToken ct) =>
{
    var result = (await RenderAsync(Profile(tap.Device, tap.Orientation), tap.Dashboard, tap.View, tap.Page, false, ct)).Result;
    var hit = result?.Hits.LastOrDefault(h => h.Rect.Contains(tap.X, tap.Y));
    var page = result?.Page ?? 0;
    int? showView = null;
    string? viewPath = null;
    switch (hit?.Action)
    {
        case TapAction.ShowView:
            // The page decides where to go; HA's own dashboard toggle navigates HA by the view's path, as HA's tabs do.
            showView = hit.Target;
            page = 0;
            var views = Dashboard.Parse(await source.GetDashboardConfigAsync(NullIfEmpty(tap.Dashboard), ct)).Views;
            viewPath = hit.Target < views.Count && views[hit.Target].Path is { Length: > 0 } p ? p : hit.Target.ToString();
            break;
        case TapAction.Toggle: await source.CallServiceAsync("homeassistant", "toggle", hit.EntityId, ct: ct); break;
        case TapAction.Service when hit.Call is { } call: await source.CallServiceAsync(call.Domain, call.Service, call.EntityId, call.Data, ct); break;
        case TapAction.PageNext: page++; break;
        case TapAction.PagePrevious: page--; break;
    }
    return Results.Json(new { tapped = hit?.EntityId is { Length: > 0 } id ? id : null, page, view = showView, viewPath });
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

async Task<object> ToggleStateAsync(CancellationToken ct)
{
    try
    {
        var s = await toggle.GetStateAsync(ct);
        return new { s.Available, s.Installed, s.UpToDate, s.Url, s.Message };
    }
    catch (Exception ex) when (ex is HaProtocolException or InvalidOperationException or NotSupportedException)
    {
        return new { Available = false, Installed = false, UpToDate = false, Url = (string?)null, ex.Message };
    }
}

async Task<(byte[] Png, RenderResult? Result)> RenderAsync(DeviceProfile profile, string? dashboard, string? view, int page, bool eink,
    CancellationToken ct)
{
    var status = source.Status;
    if (!status.Connected && source.States.Count == 0)
        return (DashboardRenderer.RenderMessagePng(profile, "Waiting for Home Assistant", status.Message), null);
    try
    {
        var parsed = Dashboard.Parse(await source.GetDashboardConfigAsync(NullIfEmpty(dashboard), ct));
        var viewIndex = parsed.FindView(view);
        var data = parsed.Views.Count > 0 ? await dataCache.PrepareAsync(parsed.Views[viewIndex], DateTimeOffset.Now, ct) : RenderData.Empty;
        var options = new RenderOptions(viewIndex, DateTimeOffset.Now, status.Connected ? null : "Offline", Page: page, Data: data);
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

internal sealed record TapRequest(string? Dashboard, string? View, string? Device, string? Orientation, float X, float Y, int Page = 0);
