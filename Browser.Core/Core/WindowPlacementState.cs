using System;
using System.Collections.Generic;

namespace Browser.Core.Core;

public sealed record WindowPlacementState(
    int X,
    int Y,
    int Width,
    int Height,
    bool IsMaximized);

public readonly record struct PixelRect(int X, int Y, int Width, int Height);

public static class WindowPlacementCalculator
{
    public const int DefaultWidth = 1340;
    public const int DefaultHeight = 860;
    public const int MinWidthDips = 520;
    public const int MinHeightDips = 400;

    /// <summary>
    /// Ensures restored window bounds remain visible inside the best matching monitor work area
    /// even if a previously used external monitor was disconnected or its resolution/DPI changed.
    /// </summary>
    public static PixelRect ClampToMonitorWorkArea(
        WindowPlacementState? saved,
        IReadOnlyList<PixelRect> availableWorkAreas,
        PixelRect fallbackWorkArea,
        double rasterizationScale = 1.0)
    {
        double safeScale = Math.Max(1.0, rasterizationScale);
        int minW = Math.Min(fallbackWorkArea.Width, (int)Math.Ceiling(MinWidthDips * safeScale));
        int minH = Math.Min(fallbackWorkArea.Height, (int)Math.Ceiling(MinHeightDips * safeScale));

        if (saved is null || saved.Width <= 0 || saved.Height <= 0)
        {
            int defW = Math.Clamp((int)Math.Round(DefaultWidth * safeScale), minW, Math.Max(minW, fallbackWorkArea.Width));
            int defH = Math.Clamp((int)Math.Round(DefaultHeight * safeScale), minH, Math.Max(minH, fallbackWorkArea.Height));
            int cx = fallbackWorkArea.X + Math.Max(0, (fallbackWorkArea.Width - defW) / 2);
            int cy = fallbackWorkArea.Y + Math.Max(0, (fallbackWorkArea.Height - defH) / 2);
            return new PixelRect(cx, cy, defW, defH);
        }

        PixelRect targetArea = fallbackWorkArea;
        long bestIntersection = 0;
        var savedRect = new PixelRect(saved.X, saved.Y, saved.Width, saved.Height);

        foreach (var area in availableWorkAreas)
        {
            long inter = ComputeIntersectionArea(savedRect, area);
            if (inter > bestIntersection)
            {
                bestIntersection = inter;
                targetArea = area;
            }
        }

        int width = Math.Clamp(saved.Width, minW, Math.Max(minW, targetArea.Width));
        int height = Math.Clamp(saved.Height, minH, Math.Max(minH, targetArea.Height));

        int maxX = targetArea.X + Math.Max(0, targetArea.Width - width);
        int maxY = targetArea.Y + Math.Max(0, targetArea.Height - height);

        int x = bestIntersection == 0
            ? targetArea.X + Math.Max(0, (targetArea.Width - width) / 2)
            : Math.Clamp(saved.X, targetArea.X, maxX);

        int y = bestIntersection == 0
            ? targetArea.Y + Math.Max(0, (targetArea.Height - height) / 2)
            : Math.Clamp(saved.Y, targetArea.Y, maxY);

        return new PixelRect(x, y, width, height);
    }

    private static long ComputeIntersectionArea(PixelRect a, PixelRect b)
    {
        long left = Math.Max(a.X, b.X);
        long top = Math.Max(a.Y, b.Y);
        long right = Math.Min((long)a.X + a.Width, (long)b.X + b.Width);
        long bottom = Math.Min((long)a.Y + a.Height, (long)b.Y + b.Height);
        if (right <= left || bottom <= top)
        {
            return 0;
        }
        return (right - left) * (bottom - top);
    }
}
