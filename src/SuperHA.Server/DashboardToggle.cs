using System.Text.Json;
using System.Text.Json.Nodes;
using SuperHA.Core.HomeAssistant;

namespace SuperHA.Server;

/// <summary>
/// Manages the dashboard resource that adds the e-ink toggle to HA's dashboard pages. The script
/// is served from this release's git tag on jsDelivr, so it always matches the running add-on.
/// </summary>
public sealed class DashboardToggle(IDashboardSource source, ILogger<DashboardToggle> log)
{
    private const string FileName = "superha-eink.js";

    private static readonly string Repo = Environment.GetEnvironmentVariable("SUPERHA_REPO") ?? "uncled1023/SuperHA";

    /// <summary>Set in the add-on image from the add-on version; absent in local development.</summary>
    public static string? Version => Environment.GetEnvironmentVariable("SUPERHA_VERSION") is { Length: > 0 } v && v != "dev" ? v : null;

    public static string? ScriptUrl => Version is { } v ? $"https://cdn.jsdelivr.net/gh/{Repo}@v{v}/frontend/{FileName}" : null;

    public sealed record State(bool Available, bool Installed, bool UpToDate, string? Url, string Message);

    public async Task<State> GetStateAsync(CancellationToken ct)
    {
        if (ScriptUrl is null) return new(false, false, false, null, "Only available when running as the Home Assistant add-on.");
        var existing = await FindAsync(ct);
        return existing is null
            ? new(true, false, false, null, "The e-ink toggle isn't on your dashboards.")
            : new(true, true, existing.Value.Url == ScriptUrl, existing.Value.Url,
                existing.Value.Url == ScriptUrl ? "The e-ink toggle is on your dashboards." : "An older version of the toggle is installed.");
    }

    /// <summary>Adds the resource, or points an existing one at this version.</summary>
    public async Task EnableAsync(CancellationToken ct)
    {
        var url = ScriptUrl ?? throw new InvalidOperationException("Only available when running as the Home Assistant add-on.");
        var existing = await FindAsync(ct);
        if (existing is { } e)
        {
            if (e.Url == url) return;
            await source.CommandAsync(new JsonObject
            {
                ["type"] = "lovelace/resources/update", ["resource_id"] = e.Id, ["res_type"] = "module", ["url"] = url,
            }, ct);
        }
        else
        {
            await source.CommandAsync(new JsonObject { ["type"] = "lovelace/resources/create", ["res_type"] = "module", ["url"] = url }, ct);
        }
    }

    public async Task DisableAsync(CancellationToken ct)
    {
        if (await FindAsync(ct) is { } e)
            await source.CommandAsync(new JsonObject { ["type"] = "lovelace/resources/delete", ["resource_id"] = e.Id }, ct);
    }

    /// <summary>After an add-on update, move an installed toggle to the new version. Never installs it on its own.</summary>
    public async Task SyncAsync(CancellationToken ct)
    {
        try
        {
            if (ScriptUrl is not null && await FindAsync(ct) is { } e && e.Url != ScriptUrl)
            {
                await EnableAsync(ct);
                log.LogInformation("Updated the dashboard e-ink toggle to {Url}", ScriptUrl);
            }
        }
        catch (Exception ex) when (ex is HaProtocolException or InvalidOperationException)
        {
            log.LogWarning("Couldn't check the dashboard e-ink toggle: {Message}", ex.Message);
        }
    }

    private async Task<(string Id, string Url)?> FindAsync(CancellationToken ct)
    {
        var list = await source.CommandAsync(new JsonObject { ["type"] = "lovelace/resources" }, ct);
        if (list.ValueKind != JsonValueKind.Array) return null;
        foreach (var r in list.EnumerateArray())
        {
            var url = r.TryGetProperty("url", out var u) ? u.GetString() : null;
            if (url is null || !url.Contains(FileName, StringComparison.OrdinalIgnoreCase)) continue;
            var id = r.GetProperty("id");
            return (id.ValueKind == JsonValueKind.String ? id.GetString()! : id.ToString(), url);
        }
        return null;
    }
}
