using System.Text.Json;
using System.Threading.Tasks;
using Browser.Core.Core;

namespace Browser.Core.Storage;

public sealed class SettingsStore
{
    private readonly SqliteDatabase _db;
    private const string SettingsKey = "browser_settings_v1";
    private const string PlacementKey = "window_placement_v1";

    public SettingsStore(SqliteDatabase db)
    {
        _db = db;
    }

    public WindowPlacementState? LoadWindowPlacement()
    {
        var raw = GetString(PlacementKey);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<WindowPlacementState>(raw);
        }
        catch
        {
            return null;
        }
    }

    public void SaveWindowPlacement(WindowPlacementState placement)
    {
        var json = JsonSerializer.Serialize(placement);
        SetString(PlacementKey, json);
    }

    public BrowserSettings Load()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key = $k LIMIT 1";
        cmd.Parameters.AddWithValue("$k", SettingsKey);
        var raw = cmd.ExecuteScalar() as string;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new BrowserSettings();
        }

        try
        {
            var settings = JsonSerializer.Deserialize<BrowserSettings>(raw) ?? new BrowserSettings();
            if (!raw.Contains("\"StartupBehavior\"", System.StringComparison.Ordinal) && !settings.RestoreLastSession)
            {
                settings.StartupBehavior = StartupBehavior.OpenNewTabPage;
            }
            if (!raw.Contains("\"SidebarMode\"", System.StringComparison.Ordinal) && !settings.IsSidebarExpanded)
            {
                settings.SidebarMode = SidebarBehaviorMode.AlwaysCollapsed;
            }
            return settings;
        }
        catch
        {
            return new BrowserSettings();
        }
    }

    public Task SaveAsync(BrowserSettings settings)
    {
        return Task.Run(() => Save(settings));
    }

    public void Save(BrowserSettings settings)
    {
        var json = JsonSerializer.Serialize(settings);
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            INSERT INTO settings (key, value) VALUES ($k, $v)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        cmd.Parameters.AddWithValue("$k", SettingsKey);
        cmd.Parameters.AddWithValue("$v", json);
        cmd.ExecuteNonQuery();
    }

    public string? GetString(string key)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key = $k LIMIT 1";
        cmd.Parameters.AddWithValue("$k", key);
        return cmd.ExecuteScalar() as string;
    }

    public void SetString(string key, string value)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            INSERT INTO settings (key, value) VALUES ($k, $v)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        cmd.ExecuteNonQuery();
    }
}
