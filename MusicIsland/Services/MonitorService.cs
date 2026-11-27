using System.Runtime.InteropServices;
using MusicIsland.Models;
using static MusicIsland.Services.NativeMethods;

namespace MusicIsland.Services;

public sealed record MonitorBounds(
    int Index,
    string DeviceName,
    bool IsPrimary,
    double LeftDip,
    double TopDip,
    double WidthDip,
    double HeightDip,
    double DpiScale);

public static class MonitorService
{
    public static IReadOnlyList<MonitorBounds> GetAllMonitors()
    {
        var list = new List<MonitorBounds>();
        int index = 0;

        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr hMonitor, IntPtr hdcMonitor, ref RECT lprcMonitor, IntPtr dwData) =>
        {
            var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
            if (GetMonitorInfo(hMonitor, ref info))
            {
                double dpiScale = GetDpiScale(hMonitor);
                var rc = info.rcMonitor; // Work-area-independent full monitor bounds
                list.Add(new MonitorBounds(
                    Index: index++,
                    DeviceName: info.szDevice,
                    IsPrimary: (info.dwFlags & MONITORINFOF_PRIMARY) != 0,
                    LeftDip: rc.Left / dpiScale,
                    TopDip: rc.Top / dpiScale,
                    WidthDip: rc.Width / dpiScale,
                    HeightDip: rc.Height / dpiScale,
                    DpiScale: dpiScale));
            }
            return true;
        }, IntPtr.Zero);

        return list;
    }

    public static MonitorBounds GetTargetMonitor(MonitorSelectionMode mode, int specificIndex)
    {
        var monitors = GetAllMonitors();
        if (monitors.Count == 0)
        {
            return new MonitorBounds(0, "PRIMARY", true, 0, 0,
                System.Windows.SystemParameters.PrimaryScreenWidth,
                System.Windows.SystemParameters.PrimaryScreenHeight, 1.0);
        }

        switch (mode)
        {
            case MonitorSelectionMode.Cursor:
                if (GetCursorPos(out var pt))
                {
                    var hMon = MonitorFromPoint(pt, MONITOR_DEFAULTTONEAREST);
                    var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
                    if (GetMonitorInfo(hMon, ref info))
                    {
                        var match = monitors.FirstOrDefault(m => m.DeviceName == info.szDevice);
                        if (match is not null) return match;
                    }
                }
                break;

            case MonitorSelectionMode.Specific:
                if (specificIndex >= 0 && specificIndex < monitors.Count)
                {
                    return monitors[specificIndex];
                }
                break;
        }

        return monitors.FirstOrDefault(m => m.IsPrimary) ?? monitors[0];
    }

    private static double GetDpiScale(IntPtr hMonitor)
    {
        try
        {
            if (GetDpiForMonitor(hMonitor, MonitorDpiType.MDT_EFFECTIVE_DPI, out uint dpiX, out _) == 0 && dpiX > 0)
            {
                return dpiX / 96.0;
            }
        }
        catch
        {
            // Fallback to 96 DPI on older/unusual configs
        }
        return 1.0;
    }
}
