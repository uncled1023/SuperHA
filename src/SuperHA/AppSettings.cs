using Android.Content;
using SuperHA.Core.Dashboard;

namespace SuperHA;

/// <summary>
/// Connection details and dashboard layout, kept in the app's private SharedPreferences
/// (invisible in the Supernote file manager, removed on uninstall).
/// </summary>
internal sealed class AppSettings
{
    private const string File = "superha";
    private readonly ISharedPreferences _prefs;

    public AppSettings(Context context) =>
        _prefs = context.GetSharedPreferences(File, FileCreationMode.Private)!;

    public string BaseUrl
    {
        get => _prefs.GetString("base_url", "") ?? "";
        set => Edit(e => e.PutString("base_url", value.Trim()));
    }

    /// <summary>HA long-lived access token. Never log this.</summary>
    public string Token
    {
        get => _prefs.GetString("token", "") ?? "";
        set => Edit(e => e.PutString("token", value.Trim()));
    }

    public DashboardConfig Dashboard
    {
        get => DashboardConfig.FromJson(_prefs.GetString("dashboard", null));
        set => Edit(e => e.PutString("dashboard", value.ToJson()));
    }

    public bool IsConfigured =>
        Uri.TryCreate(BaseUrl, UriKind.Absolute, out _) && Token.Length > 0 && Dashboard.Tiles.Count > 0;

    private void Edit(Action<ISharedPreferencesEditor> change)
    {
        var editor = _prefs.Edit()!;
        change(editor);
        editor.Apply();
    }
}
