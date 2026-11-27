using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using System.Windows.Controls;
using Hardcodet.Wpf.TaskbarNotification;
using Microsoft.Win32;
using MusicIsland.Services;
using MusicIsland.ViewModels;
using MusicIsland.Views;

namespace MusicIsland;

public partial class App : Application
{
    private const string MutexName = "Isle_SingleInstance_Mutex";
    private const string SignalEventName = "Isle_ShowSignal_Event";

    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private EventWaitHandle? _signalEvent;
    private RegisteredWaitHandle? _signalWaitHandle;

    private SettingsService? _settingsService;
    private MediaSessionService? _mediaSessionService;
    private MediaControlService? _mediaControlService;
    private AudioVisualizerService? _visualizerService;
    private LyricsService? _lyricsService;
    private HotkeyService? _hotkeyService;
    private IslandViewModel? _islandViewModel;
    private IslandWindow? _islandWindow;
    private SettingsWindow? _settingsWindow;
    private TaskbarIcon? _trayIcon;
    private MenuItem? _pauseResumeMenuItem;
    private MenuItem? _startupMenuItem;
    private Icon? _generatedIcon;

    protected override async void OnStartup(StartupEventArgs e)
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            AppLogger.Error("Unhandled AppDomain exception", args.ExceptionObject as Exception);
        DispatcherUnhandledException += (_, args) =>
        {
            AppLogger.Error("Unhandled Dispatcher exception", args.Exception);
        };
        TaskScheduler.UnobservedTaskException += (_, args) =>
            AppLogger.Error("Unobserved task exception", args.Exception);

        base.OnStartup(e);

        try
        {

        _singleInstanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        _ownsMutex = createdNew;
        if (!createdNew)
        {
            try
            {
                using var evt = EventWaitHandle.OpenExisting(SignalEventName);
                evt.Set();
            }
            catch
            {
                // Ignore if primary instance isn't ready
            }
            Shutdown();
            return;
        }

        _signalEvent = new EventWaitHandle(false, EventResetMode.AutoReset, SignalEventName);
        _signalWaitHandle = ThreadPool.RegisterWaitForSingleObject(
            _signalEvent,
            (_, _) =>
            {
                AppLogger.Info("Second-instance signal received; flashing island.");
                Dispatcher.BeginInvoke(() => _islandViewModel?.ShowNow());
            },
            null,
            Timeout.Infinite,
            executeOnlyOnce: false);

        AppLogger.Info("Isle starting up.");

        _settingsService = new SettingsService();
        _mediaSessionService = new MediaSessionService(Dispatcher, _settingsService);
        _mediaControlService = new MediaControlService(_mediaSessionService);
        _visualizerService = new AudioVisualizerService();
        _lyricsService = new LyricsService();
        _hotkeyService = new HotkeyService();

        _islandViewModel = new IslandViewModel(
            _mediaSessionService,
            _mediaControlService,
            _visualizerService,
            _lyricsService,
            _settingsService,
            Dispatcher);

        _islandViewModel.PropertyChanged += OnIslandViewModelPropertyChanged;

        _islandWindow = new IslandWindow(
            _islandViewModel,
            _settingsService,
            OpenSettings,
            Shutdown);

        // Ensure HWND is created while keeping window hidden
        _islandWindow.Show();
        _islandWindow.Hide();

        SetupTrayIcon();
        SetupHotkeys();

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.SessionSwitch += OnSessionSwitch;

        await _mediaSessionService.InitializeAsync();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Fatal error in OnStartup", ex);
        }
    }

    private void SetupTrayIcon()
    {
        _generatedIcon = CreateTrayIcon();

        var menu = new ContextMenu();

        var showItem = new MenuItem { Header = "Show island now" };
        showItem.Click += (_, _) => _islandViewModel?.ShowNow();

        var settingsItem = new MenuItem { Header = "Settings" };
        settingsItem.Click += (_, _) => OpenSettings();

        _pauseResumeMenuItem = new MenuItem { Header = "Pause island (disable)" };
        _pauseResumeMenuItem.Click += (_, _) => _islandViewModel?.ToggleManuallyDisabled();

        _startupMenuItem = new MenuItem
        {
            Header = "Start with Windows",
            IsCheckable = true,
            IsChecked = StartupService.IsEnabled()
        };
        _startupMenuItem.Click += (_, _) =>
        {
            bool enabled = _startupMenuItem.IsChecked;
            StartupService.SetEnabled(enabled);
            _settingsService?.Update(s => s.StartWithWindows = enabled);
        };

        var quitItem = new MenuItem { Header = "Quit" };
        quitItem.Click += (_, _) => Shutdown();

        menu.Items.Add(showItem);
        menu.Items.Add(settingsItem);
        menu.Items.Add(_pauseResumeMenuItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(_startupMenuItem);
        menu.Items.Add(new Separator());
        menu.Items.Add(quitItem);

        _trayIcon = new TaskbarIcon
        {
            Icon = _generatedIcon,
            ToolTipText = "Isle",
            ContextMenu = menu
        };
        _trayIcon.TrayLeftMouseUp += (_, _) => _islandViewModel?.ShowNow();
    }

    private void SetupHotkeys()
    {
        if (_hotkeyService is null) return;
        _hotkeyService.Initialize();
        _hotkeyService.HotkeyPressed += async (_, action) =>
        {
            if (_mediaControlService is null || _islandViewModel is null) return;
            switch (action)
            {
                case HotkeyAction.Next:
                    await _mediaControlService.NextAsync();
                    break;
                case HotkeyAction.Previous:
                    await _mediaControlService.PreviousAsync();
                    break;
                case HotkeyAction.PlayPause:
                    await _mediaControlService.TogglePlayPauseAsync();
                    break;
                case HotkeyAction.ToggleIsland:
                    _islandViewModel.ToggleIsland();
                    break;
            }
        };
    }

    private void OnIslandViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (_islandViewModel is null) return;

        if (e.PropertyName == nameof(IslandViewModel.TrayTooltip) && _trayIcon is not null)
        {
            _trayIcon.ToolTipText = _islandViewModel.TrayTooltip;
        }
        else if (e.PropertyName == nameof(IslandViewModel.IsManuallyDisabled) && _pauseResumeMenuItem is not null)
        {
            _pauseResumeMenuItem.Header = _islandViewModel.IsManuallyDisabled
                ? "Resume island (enable)"
                : "Pause island (disable)";
        }
    }

    private void OpenSettings()
    {
        if (_settingsService is null) return;

        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        var vm = new SettingsViewModel(_settingsService);
        _settingsWindow = new SettingsWindow(vm);
        _settingsWindow.Closed += (_, _) =>
        {
            _settingsWindow = null;
            if (_startupMenuItem is not null)
            {
                _startupMenuItem.IsChecked = StartupService.IsEnabled();
            }
        };
        _settingsWindow.Show();
    }

    private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            Dispatcher.BeginInvoke(async () =>
            {
                AppLogger.Info("System resumed from sleep; reinitializing SMTC.");
                if (_mediaSessionService is not null)
                {
                    await _mediaSessionService.ReinitializeAsync();
                }
            });
        }
    }

    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.RemoteConnect)
        {
            Dispatcher.BeginInvoke(async () =>
            {
                AppLogger.Info($"Session switch ({e.Reason}); reinitializing SMTC.");
                if (_mediaSessionService is not null)
                {
                    await _mediaSessionService.ReinitializeAsync();
                }
            });
        }
    }

    private static Icon CreateTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using var g = Graphics.FromImage(bmp);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using (var bgBrush = new SolidBrush(Color.FromArgb(255, 18, 18, 22)))
        using (var path = new GraphicsPath())
        {
            int r = 8;
            path.AddArc(1, 1, r, r, 180, 90);
            path.AddArc(31 - r, 1, r, r, 270, 90);
            path.AddArc(31 - r, 31 - r, r, r, 0, 90);
            path.AddArc(1, 31 - r, r, r, 90, 90);
            path.CloseFigure();
            g.FillPath(bgBrush, path);
        }

        // Draw a crisp music note
        using var noteBrush = new SolidBrush(Color.White);
        using var notePen = new Pen(Color.White, 2.4f);
        g.FillEllipse(noteBrush, 8, 19, 7, 6);
        g.FillEllipse(noteBrush, 18, 17, 7, 6);
        g.DrawLine(notePen, 14, 21, 14, 9);
        g.DrawLine(notePen, 24, 19, 24, 7);
        g.DrawLine(notePen, 13, 9, 25, 7);

        return Icon.FromHandle(bmp.GetHicon());
    }

    protected override void OnExit(ExitEventArgs e)
    {
        AppLogger.Info("Isle shutting down.");

        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        SystemEvents.SessionSwitch -= OnSessionSwitch;

        _signalWaitHandle?.Unregister(null);
        _signalEvent?.Dispose();

        _hotkeyService?.Dispose();
        _islandViewModel?.Dispose();
        _visualizerService?.Dispose();
        _mediaSessionService?.Dispose();
        _lyricsService?.Dispose();
        _settingsService?.SaveNow();
        _settingsService?.Dispose();

        _trayIcon?.Dispose();
        _generatedIcon?.Dispose();

        if (_ownsMutex)
        {
            _singleInstanceMutex?.ReleaseMutex();
        }
        _singleInstanceMutex?.Dispose();

        base.OnExit(e);
    }
}
