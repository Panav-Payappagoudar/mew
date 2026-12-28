using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Browser.Core.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Windows.Graphics;
using WinRT.Interop;

namespace Browser.Services;

public sealed class WindowPlacementHelper : IDisposable
{
    private const uint WmGetMinMaxInfo = 0x0024;
    private const uint WmDpiChanged = 0x02E0;
    private const uint MonitorDefaultToNearest = 2;
    private const uint MonitorInfoFlagPrimary = 1;
    private static readonly nuint SubclassId = 0x4D455731; // "MEW1"

    private delegate IntPtr SubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, nuint uIdSubclass, nuint dwRefData);
    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData);

    private readonly IntPtr _hwnd;
    private readonly SubclassProc _subclassProc;
    private bool _subclassInstalled;
    private bool _disposed;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool SetWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, nuint uIdSubclass, nuint dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern bool RemoveWindowSubclass(IntPtr hWnd, SubclassProc pfnSubclass, nuint uIdSubclass);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    public event Action? DpiChanged;

    public WindowPlacementHelper(Window window)
    {
        _hwnd = WindowNative.GetWindowHandle(window);
        _subclassProc = OnSubclassMessage;
        if (_hwnd != IntPtr.Zero)
        {
            _subclassInstalled = SetWindowSubclass(_hwnd, _subclassProc, SubclassId, 0);
        }
    }

    public double CurrentScale => _hwnd == IntPtr.Zero
        ? 1.0
        : Math.Max(1.0, GetDpiForWindow(_hwnd) / 96.0);

    public PixelRect GetPrimaryOrWindowWorkArea()
    {
        var areas = EnumerateWorkAreas(out var primary);
        if (primary is { } prim) return prim;
        if (_hwnd != IntPtr.Zero)
        {
            var hMon = MonitorFromWindow(_hwnd, MonitorDefaultToNearest);
            if (TryGetWorkArea(hMon, out var rect)) return rect;
        }
        return areas.Count > 0 ? areas[0] : new PixelRect(0, 0, 1920, 1040);
    }

    public void ApplyInitialPlacement(AppWindow appWindow, WindowPlacementState? saved)
    {
        var areas = EnumerateWorkAreas(out var primary);
        var fallbackRect = primary ?? (areas.Count > 0 ? areas[0] : new PixelRect(0, 0, 1920, 1040));

        var safe = WindowPlacementCalculator.ClampToMonitorWorkArea(saved, areas, fallbackRect, CurrentScale);
        appWindow.MoveAndResize(new RectInt32(safe.X, safe.Y, safe.Width, safe.Height));

        if (saved?.IsMaximized == true &&
            appWindow.Presenter is OverlappedPresenter presenter &&
            presenter.IsMaximizable)
        {
            presenter.Maximize();
        }
    }

    public static RectInt32 ClampPopupBoundsToDisplay(int x, int y, int width, int height)
    {
        var hMon = MonitorFromPoint(new POINT { X = x, Y = y }, MonitorDefaultToNearest);
        var wa = TryGetWorkArea(hMon, out var rect) ? rect : new PixelRect(0, 0, 1920, 1040);
        int w = Math.Min(width, wa.Width);
        int h = Math.Min(height, wa.Height);
        int clampedX = Math.Clamp(x, wa.X, wa.X + Math.Max(0, wa.Width - w));
        int clampedY = Math.Clamp(y, wa.Y, wa.Y + Math.Max(0, wa.Height - h));
        return new RectInt32(clampedX, clampedY, w, h);
    }

    private static List<PixelRect> EnumerateWorkAreas(out PixelRect? primary)
    {
        var list = new List<PixelRect>();
        PixelRect? foundPrimary = null;

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr _, ref RECT _, IntPtr _) =>
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(hMonitor, ref mi))
            {
                var rect = new PixelRect(
                    mi.rcWork.Left,
                    mi.rcWork.Top,
                    Math.Max(1, mi.rcWork.Right - mi.rcWork.Left),
                    Math.Max(1, mi.rcWork.Bottom - mi.rcWork.Top));
                list.Add(rect);
                if ((mi.dwFlags & MonitorInfoFlagPrimary) != 0)
                {
                    foundPrimary = rect;
                }
            }
            return true;
        }, IntPtr.Zero);

        primary = foundPrimary;
        return list;
    }

    private static bool TryGetWorkArea(IntPtr hMonitor, out PixelRect rect)
    {
        if (hMonitor != IntPtr.Zero)
        {
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(hMonitor, ref mi))
            {
                rect = new PixelRect(
                    mi.rcWork.Left,
                    mi.rcWork.Top,
                    Math.Max(1, mi.rcWork.Right - mi.rcWork.Left),
                    Math.Max(1, mi.rcWork.Bottom - mi.rcWork.Top));
                return true;
            }
        }
        rect = default;
        return false;
    }

    private IntPtr OnSubclassMessage(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam, nuint uIdSubclass, nuint dwRefData)
    {
        if (uMsg == WmGetMinMaxInfo && lParam != IntPtr.Zero)
        {
            var res = DefSubclassProc(hWnd, uMsg, wParam, lParam);
            double scale = CurrentScale;
            var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
            mmi.ptMinTrackSize.X = Math.Max(mmi.ptMinTrackSize.X, (int)Math.Ceiling(WindowPlacementCalculator.MinWidthDips * scale));
            mmi.ptMinTrackSize.Y = Math.Max(mmi.ptMinTrackSize.Y, (int)Math.Ceiling(WindowPlacementCalculator.MinHeightDips * scale));
            Marshal.StructureToPtr(mmi, lParam, false);
            return res;
        }

        if (uMsg == WmDpiChanged)
        {
            DpiChanged?.Invoke();
        }

        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_subclassInstalled && _hwnd != IntPtr.Zero)
        {
            _subclassInstalled = false;
            RemoveWindowSubclass(_hwnd, _subclassProc, SubclassId);
        }
    }
}
