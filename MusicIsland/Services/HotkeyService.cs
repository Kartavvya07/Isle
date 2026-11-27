using System.Runtime.InteropServices;
using System.Windows.Interop;
using static MusicIsland.Services.NativeMethods;

namespace MusicIsland.Services;

public enum HotkeyAction
{
    Next = 1,
    Previous = 2,
    PlayPause = 3,
    ToggleIsland = 4
}

public sealed class HotkeyService : IDisposable
{
    private const uint VkLeft = 0x25;
    private const uint VkUp = 0x26;
    private const uint VkRight = 0x27;
    private const uint VkSpace = 0x20;

    private HwndSource? _source;
    private readonly List<int> _registeredIds = [];
    private bool _disposed;

    public event EventHandler<HotkeyAction>? HotkeyPressed;

    public void Initialize()
    {
        if (_source is not null) return;

        var parameters = new HwndSourceParameters("IsleHotkeyWindow")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        };

        _source = new HwndSource(parameters);
        _source.AddHook(WndProc);

        Register((int)HotkeyAction.Next, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VkRight, "Ctrl+Alt+Right");
        Register((int)HotkeyAction.Previous, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VkLeft, "Ctrl+Alt+Left");
        Register((int)HotkeyAction.PlayPause, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VkSpace, "Ctrl+Alt+Space");
        Register((int)HotkeyAction.ToggleIsland, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VkUp, "Ctrl+Alt+Up");
    }

    private void Register(int id, uint modifiers, uint vk, string label)
    {
        if (_source is null) return;

        if (RegisterHotKey(_source.Handle, id, modifiers, vk))
        {
            _registeredIds.Add(id);
        }
        else
        {
            var err = Marshal.GetLastWin32Error();
            AppLogger.Warn($"Failed to register global hotkey {label} (Win32 error {err}).");
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY)
        {
            int id = wParam.ToInt32();
            if (Enum.IsDefined(typeof(HotkeyAction), id))
            {
                HotkeyPressed?.Invoke(this, (HotkeyAction)id);
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        if (_source is not null)
        {
            foreach (var id in _registeredIds)
            {
                UnregisterHotKey(_source.Handle, id);
            }
            _registeredIds.Clear();
            _source.RemoveHook(WndProc);
            _source.Dispose();
            _source = null;
        }
    }
}
