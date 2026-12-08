using Android.Content;

namespace SuperHA;

/// <summary>
/// Connection details and which dashboard to show, kept in the app's private SharedPreferences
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

    /// <summary>The dashboard's url_path in HA; empty for the default dashboard.</summary>
    public string DashboardPath
    {
        get => _prefs.GetString("dashboard", "") ?? "";
        set => Edit(e => e.PutString("dashboard", value.Trim()));
    }

    /// <summary>Which view (tab) of the dashboard, from 0.</summary>
    public int ViewIndex
    {
        get => _prefs.GetInt("view", 0);
        set => Edit(e => e.PutInt("view", Math.Max(0, value)));
    }

    public bool IsConfigured => Uri.TryCreate(BaseUrl, UriKind.Absolute, out _) && Token.Length > 0;

    private void Edit(Action<ISharedPreferencesEditor> change)
    {
        var editor = _prefs.Edit()!;
        change(editor);
        editor.Apply();
    }
}
