using CommunityToolkit.Mvvm.ComponentModel;
using MusicIsland.Models;
using MusicIsland.Services;

namespace MusicIsland.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    private readonly SettingsService _settingsService;
    private bool _isInitializing = true;

    public IReadOnlyList<MonitorOption> Monitors { get; }

    [ObservableProperty] private double _autoExpandSeconds;
    [ObservableProperty] private double _hideAfterPausedSeconds;
    [ObservableProperty] private MonitorSelectionMode _monitorMode;
    [ObservableProperty] private int _monitorIndex;
    [ObservableProperty] private double _topMargin;
    [ObservableProperty] private bool _enableVisualizer;
    [ObservableProperty] private bool _enableLyrics;
    [ObservableProperty] private bool _hideInFullscreen;
    [ObservableProperty] private bool _startWithWindows;
    [ObservableProperty] private string _excludedApps = string.Empty;
    [ObservableProperty] private AccentColorMode _accentMode;

    public bool IsSpecificMonitorSelected => MonitorMode == MonitorSelectionMode.Specific;

    public SettingsViewModel(SettingsService settingsService)
    {
        _settingsService = settingsService;

        var mons = MonitorService.GetAllMonitors();
        Monitors = mons.Select(m => new MonitorOption(
            m.Index,
            $"Display {m.Index + 1}{(m.IsPrimary ? " (Primary)" : "")} — {(int)(m.WidthDip * m.DpiScale)}×{(int)(m.HeightDip * m.DpiScale)}"
        )).ToList();

        var s = settingsService.Current;
        _autoExpandSeconds = s.AutoExpandSeconds;
        _hideAfterPausedSeconds = s.HideAfterPausedSeconds;
        _monitorMode = s.MonitorMode;
        _monitorIndex = Math.Clamp(s.MonitorIndex, 0, Math.Max(0, Monitors.Count - 1));
        _topMargin = s.TopMargin;
        _enableVisualizer = s.EnableVisualizer;
        _enableLyrics = s.EnableLyrics;
        _hideInFullscreen = s.HideInFullscreen;
        _startWithWindows = StartupService.IsEnabled();
        _excludedApps = s.ExcludedApps;
        _accentMode = s.AccentMode;

        _isInitializing = false;
    }

    partial void OnAutoExpandSecondsChanged(double value) => Save();
    partial void OnHideAfterPausedSecondsChanged(double value) => Save();
    partial void OnMonitorModeChanged(MonitorSelectionMode value)
    {
        OnPropertyChanged(nameof(IsSpecificMonitorSelected));
        Save();
    }
    partial void OnMonitorIndexChanged(int value) => Save();
    partial void OnTopMarginChanged(double value) => Save();
    partial void OnEnableVisualizerChanged(bool value) => Save();
    partial void OnEnableLyricsChanged(bool value) => Save();
    partial void OnHideInFullscreenChanged(bool value) => Save();
    partial void OnExcludedAppsChanged(string value) => Save();
    partial void OnAccentModeChanged(AccentColorMode value) => Save();

    partial void OnStartWithWindowsChanged(bool value)
    {
        if (_isInitializing) return;
        StartupService.SetEnabled(value);
        Save();
    }

    private void Save()
    {
        if (_isInitializing) return;
        _settingsService.Update(s =>
        {
            s.AutoExpandSeconds = AutoExpandSeconds;
            s.HideAfterPausedSeconds = HideAfterPausedSeconds;
            s.MonitorMode = MonitorMode;
            s.MonitorIndex = MonitorIndex;
            s.TopMargin = TopMargin;
            s.EnableVisualizer = EnableVisualizer;
            s.EnableLyrics = EnableLyrics;
            s.HideInFullscreen = HideInFullscreen;
            s.StartWithWindows = StartWithWindows;
            s.ExcludedApps = ExcludedApps;
            s.AccentMode = AccentMode;
        });
    }
}

public sealed record MonitorOption(int Index, string Label);
