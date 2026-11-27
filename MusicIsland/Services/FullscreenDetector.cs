using System.Runtime.InteropServices;
using static MusicIsland.Services.NativeMethods;

namespace MusicIsland.Services;

public static class FullscreenDetector
{
    public static bool IsFullscreenAppActive()
    {
        try
        {
            var hr = SHQueryUserNotificationState(out var state);
            if (hr != 0) return false;

            if (state is QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN
                or QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE)
            {
                return true;
            }

            // QUNS_BUSY can occasionally fire for non-fullscreen states on Windows 11;
            // confirm the foreground window actually covers the monitor bounds.
            if (state == QUERY_USER_NOTIFICATION_STATE.QUNS_BUSY)
            {
                return IsForegroundWindowFullscreen();
            }

            return false;
        }
        catch (Exception ex)
        {
            AppLogger.Error("SHQueryUserNotificationState failed.", ex);
            return false;
        }
    }

    private static bool IsForegroundWindowFullscreen()
    {
        var fg = GetForegroundWindow();
        if (fg == IntPtr.Zero) return false;
        if (!GetWindowRect(fg, out var rect)) return false;

        var hMon = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFOEX { cbSize = Marshal.SizeOf<MONITORINFOEX>() };
        if (!GetMonitorInfo(hMon, ref info)) return false;

        var mon = info.rcMonitor;
        return rect.Left <= mon.Left
            && rect.Top <= mon.Top
            && rect.Right >= mon.Right
            && rect.Bottom >= mon.Bottom;
    }
}
