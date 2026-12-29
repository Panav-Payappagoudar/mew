using System;
using System.Collections.Generic;
using Browser.Core.Navigation;

namespace Browser.Core.Storage;

public sealed record SiteZoomEntry(string Origin, double ZoomFactor, DateTimeOffset UpdatedUtc);

public sealed class SiteZoomStore
{
    private readonly SqliteDatabase _db;

    public SiteZoomStore(SqliteDatabase db)
    {
        _db = db;
    }

    public double? GetZoom(string? urlOrOrigin)
    {
        var origin = SecurityNavigationPolicy.NormalizeOrigin(urlOrOrigin);
        if (origin is null) return null;

        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT zoom_factor FROM site_zoom WHERE origin = $o";
        cmd.Parameters.AddWithValue("$o", origin);
        var val = cmd.ExecuteScalar();
        return val is double d ? Math.Clamp(d, 0.5, 2.5) : null;
    }

    public void SetZoom(string? urlOrOrigin, double zoomFactor)
    {
        var origin = SecurityNavigationPolicy.NormalizeOrigin(urlOrOrigin);
        if (origin is null) return;

        var clamped = Math.Clamp(Math.Round(zoomFactor, 2), 0.5, 2.5);
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            INSERT INTO site_zoom (origin, zoom_factor, updated_utc)
            VALUES ($o, $z, $u)
            ON CONFLICT(origin) DO UPDATE SET zoom_factor = excluded.zoom_factor, updated_utc = excluded.updated_utc
            """;
        cmd.Parameters.AddWithValue("$o", origin);
        cmd.Parameters.AddWithValue("$z", clamped);
        cmd.Parameters.AddWithValue("$u", DateTimeOffset.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public void ClearZoom(string? urlOrOrigin)
    {
        var origin = SecurityNavigationPolicy.NormalizeOrigin(urlOrOrigin);
        if (origin is null) return;

        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM site_zoom WHERE origin = $o";
        cmd.Parameters.AddWithValue("$o", origin);
        cmd.ExecuteNonQuery();
    }

    public static double ResolveDesiredZoomForTab(
        string? url,
        bool isPrivate,
        SiteZoomStore? store,
        double defaultZoomFactor)
    {
        if (!isPrivate && store?.GetZoom(url) is { } storedZoom)
        {
            return storedZoom;
        }
        return defaultZoomFactor;
    }

    public static void PropagateDefaultZoomToTabs(
        IReadOnlyList<Browser.Core.Tabs.BrowserTabModel> tabs,
        bool windowIsPrivate,
        SiteZoomStore? store,
        double defaultZoomFactor,
        Func<Guid, bool> isLiveHostFunc,
        Action<Browser.Core.Tabs.BrowserTabModel, double> applyLiveHostFunc)
    {
        foreach (var tab in tabs)
        {
            bool isPriv = tab.IsPrivate || windowIsPrivate;
            double? perSite = !isPriv ? store?.GetZoom(tab.Url) : null;
            if (perSite is { } siteZoom)
            {
                if (isLiveHostFunc(tab.Id))
                {
                    applyLiveHostFunc(tab, siteZoom);
                }
                else
                {
                    tab.ZoomFactor = siteZoom;
                }
                continue;
            }

            // Preserve explicit manual zoom on private tabs unless reset; otherwise follow the updated default zoom
            if (isPriv && tab.HasCustomZoom)
            {
                continue;
            }

            if (isLiveHostFunc(tab.Id))
            {
                applyLiveHostFunc(tab, defaultZoomFactor);
            }
            else if (!tab.HasCustomZoom)
            {
                tab.ZoomFactor = defaultZoomFactor;
            }
        }
    }

    public IReadOnlyList<SiteZoomEntry> GetAll()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT origin, zoom_factor, updated_utc FROM site_zoom ORDER BY origin ASC";
        using var r = cmd.ExecuteReader();
        var list = new List<SiteZoomEntry>();
        while (r.Read())
        {
            list.Add(new SiteZoomEntry(r.GetString(0), r.GetDouble(1), DateTimeOffset.Parse(r.GetString(2))));
        }
        return list;
    }

    public void ClearAll()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM site_zoom";
        cmd.ExecuteNonQuery();
    }
}
