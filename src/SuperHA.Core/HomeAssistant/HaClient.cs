using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace SuperHA.Core.HomeAssistant;

/// <summary>
/// Minimal client for the Home Assistant REST API, authenticated with a long-lived access token.
/// See https://developers.home-assistant.io/docs/api/rest/.
/// </summary>
public sealed class HaClient : IDisposable
{
    private readonly HttpClient _http;

    /// <param name="baseUrl">e.g. <c>http://homeassistant.local:8123</c></param>
    /// <param name="token">A long-lived access token from the HA user profile page.</param>
    /// <param name="handler">Optional handler, for tests.</param>
    public HaClient(Uri baseUrl, string token, HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        // Relative paths below ("api/...") need a trailing slash, or the last path segment is dropped.
        _http.BaseAddress = baseUrl.AbsoluteUri.EndsWith('/') ? baseUrl : new Uri(baseUrl.AbsoluteUri + "/");
        _http.Timeout = TimeSpan.FromSeconds(20);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
    }

    /// <summary>Checks the URL and token. HA answers <c>{"message": "API running."}</c>.</summary>
    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("api/", ct).ConfigureAwait(false);
        return response.IsSuccessStatusCode;
    }

    public async Task<IReadOnlyList<EntityState>> GetStatesAsync(CancellationToken ct = default) =>
        await _http.GetFromJsonAsync("api/states", HaJsonContext.Default.ListEntityState, ct).ConfigureAwait(false)
        ?? [];

    /// <summary>Returns only the requested entities, in the requested order; missing ones are skipped.</summary>
    public async Task<IReadOnlyList<EntityState>> GetStatesAsync(IEnumerable<string> entityIds, CancellationToken ct = default)
    {
        var all = (await GetStatesAsync(ct).ConfigureAwait(false)).ToDictionary(s => s.EntityId);
        return entityIds.Select(id => all.GetValueOrDefault(id)).OfType<EntityState>().ToList();
    }

    public async Task CallServiceAsync(string domain, string service, string entityId, CancellationToken ct = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"api/services/{domain}/{service}", new ServiceTarget(entityId), HaJsonContext.Default.ServiceTarget, ct)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>Calls <c>homeassistant.toggle</c>, which works for lights, switches, fans, input_booleans, etc.</summary>
    public Task ToggleAsync(string entityId, CancellationToken ct = default) =>
        CallServiceAsync("homeassistant", "toggle", entityId, ct);

    public void Dispose() => _http.Dispose();
}
