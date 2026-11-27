using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MusicIsland.Models;
using MusicIsland.Services;

namespace MusicIsland.ViewModels;

public sealed partial class IslandViewModel : ObservableObject, IDisposable
{
    private readonly MediaSessionService _sessionService;
    private readonly MediaControlService _controlService;
    private readonly AudioVisualizerService _visualizerService;
    private readonly LyricsService _lyricsService;
    private readonly SettingsService _settingsService;
    private readonly Dispatcher _dispatcher;

    private readonly DispatcherTimer _autoExpandTimer;
    private readonly DispatcherTimer _hoverLeaveTimer;
    private readonly DispatcherTimer _pauseHideTimer;
    private readonly DispatcherTimer _progressTimer;
    private readonly DispatcherTimer _fullscreenTimer;

    private MediaInfo _currentMedia = new();
    private string _lastTrackKey = string.Empty;
    private bool _isMouseOver;
    private DateTimeOffset? _snoozeUntil;
    private CancellationTokenSource? _lyricsCts;
    private IReadOnlyList<LyricLine> _lyricLines = [];
    private int _lastLyricIndex = -1;
    private bool _disposed;

    [ObservableProperty] private IslandState _state = IslandState.Hidden;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private string _artist = string.Empty;
    [ObservableProperty] private string _album = string.Empty;
    [ObservableProperty] private BitmapSource? _albumArt;
    [ObservableProperty] private Color _accentColor = Colors.White;
    [ObservableProperty] private string _sourceAppName = string.Empty;
    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private bool _isLive;
    [ObservableProperty] private TimeSpan _position;
    [ObservableProperty] private TimeSpan _duration;
    [ObservableProperty] private double _progressRatio;
    [ObservableProperty] private string _positionText = "0:00";
    [ObservableProperty] private string _durationText = "0:00";

    [ObservableProperty] private bool _canPlayPause;
    [ObservableProperty] private bool _canNext;
    [ObservableProperty] private bool _canPrevious;
    [ObservableProperty] private bool _canStop;
    [ObservableProperty] private bool _canSeek;
    [ObservableProperty] private bool _showShuffle;
    [ObservableProperty] private bool _isShuffleActive;
    [ObservableProperty] private bool _showRepeat;
    [ObservableProperty] private RepeatMode _repeatMode;

    [ObservableProperty] private bool _isManuallyDisabled;
    [ObservableProperty] private bool _hasLyrics;
    [ObservableProperty] private bool _showLyrics;
    [ObservableProperty] private string _currentLyricLine = string.Empty;
    [ObservableProperty] private string _nextLyricLine = string.Empty;

    [ObservableProperty] private float[] _visualizerBands = new float[AudioVisualizerService.BandCount];
    [ObservableProperty] private float _overallAudioLevel;
    [ObservableProperty] private bool _isVisualizerEnabled = true;

    public string TrayTooltip => string.IsNullOrWhiteSpace(Title)
        ? "Isle"
        : string.IsNullOrWhiteSpace(Artist) ? Title : $"{Artist} — {Title}";

    public event EventHandler? TrackContentChanged;

    public IslandViewModel(
        MediaSessionService sessionService,
        MediaControlService controlService,
        AudioVisualizerService visualizerService,
        LyricsService lyricsService,
        SettingsService settingsService,
        Dispatcher dispatcher)
    {
        _sessionService = sessionService;
        _controlService = controlService;
        _visualizerService = visualizerService;
        _lyricsService = lyricsService;
        _settingsService = settingsService;
        _dispatcher = dispatcher;

        _autoExpandTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher);
        _autoExpandTimer.Tick += (_, _) =>
        {
            _autoExpandTimer.Stop();
            if (!_isMouseOver && State == IslandState.Expanded)
            {
                TransitionTo(IslandState.Compact);
            }
        };

        _hoverLeaveTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(600)
        };
        _hoverLeaveTimer.Tick += (_, _) =>
        {
            _hoverLeaveTimer.Stop();
            if (!_isMouseOver && !_autoExpandTimer.IsEnabled && State == IslandState.Expanded)
            {
                TransitionTo(IslandState.Compact);
            }
        };

        _pauseHideTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher);
        _pauseHideTimer.Tick += (_, _) =>
        {
            _pauseHideTimer.Stop();
            if (!IsPlaying)
            {
                TransitionTo(IslandState.Hidden);
            }
        };

        _progressTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(250)
        };
        _progressTimer.Tick += (_, _) => UpdateInterpolatedPosition();

        _fullscreenTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(1500)
        };
        _fullscreenTimer.Tick += (_, _) => EvaluateVisibilityRules();

        _sessionService.MediaChanged += OnMediaChanged;
        _sessionService.PlaybackChanged += OnPlaybackChanged;
        _sessionService.TimelineChanged += OnTimelineChanged;
        _visualizerService.BandsUpdated += OnVisualizerBandsUpdated;
        _settingsService.SettingsChanged += OnSettingsChanged;

        IsVisualizerEnabled = _settingsService.Current.EnableVisualizer;
    }

    private void OnSettingsChanged(object? sender, AppSettings settings)
    {
        IsVisualizerEnabled = settings.EnableVisualizer;
        UpdateAccentColor();
        UpdateVisualizerState();
        EvaluateVisibilityRules();
    }

    private void OnMediaChanged(object? sender, MediaInfo media)
    {
        bool wasEmpty = !_currentMedia.HasContent;
        _currentMedia = media;

        if (!media.HasContent && media.Status == PlaybackStatus.Closed)
        {
            _lastTrackKey = string.Empty;
            ApplyMediaInfo(media);
            ClearLyrics();
            _pauseHideTimer.Stop();
            TransitionTo(IslandState.Hidden);
            return;
        }

        var trackKey = media.TrackKey;
        bool trackChanged = !string.Equals(trackKey, _lastTrackKey, StringComparison.Ordinal);
        _lastTrackKey = trackKey;

        ApplyMediaInfo(media);

        if (trackChanged)
        {
            TrackContentChanged?.Invoke(this, EventArgs.Empty);
            if (_settingsService.Current.EnableLyrics)
            {
                _ = FetchLyricsAsync(media);
            }
            else
            {
                ClearLyrics();
            }
        }

        if (media.IsPlaying)
        {
            _pauseHideTimer.Stop();
            if (State == IslandState.Hidden || (trackChanged && (State == IslandState.Compact || wasEmpty)))
            {
                AutoExpand();
            }
        }
        else
        {
            StartPauseHideTimer();
        }

        UpdateProgressTimer();
        UpdateVisualizerState();
        EvaluateVisibilityRules();
    }

    private void OnPlaybackChanged(object? sender, MediaInfo media)
    {
        bool wasPlaying = _currentMedia.IsPlaying;
        _currentMedia = media;
        ApplyMediaInfo(media);

        if (media.IsPlaying)
        {
            _pauseHideTimer.Stop();
            if (!wasPlaying && State == IslandState.Hidden)
            {
                AutoExpand();
            }
        }
        else if (wasPlaying)
        {
            StartPauseHideTimer();
        }

        UpdateProgressTimer();
        UpdateVisualizerState();
        EvaluateVisibilityRules();
    }

    private void OnTimelineChanged(object? sender, MediaInfo media)
    {
        _currentMedia = media;
        Duration = media.Duration;
        DurationText = FormatTime(media.Duration);
        IsLive = media.IsLive;
        UpdateInterpolatedPosition();
    }

    private void ApplyMediaInfo(MediaInfo media)
    {
        Title = string.IsNullOrWhiteSpace(media.Title) ? "Unknown Title" : media.Title;
        Artist = media.Artist;
        Album = media.Album;
        AlbumArt = media.AlbumArt;
        SourceAppName = media.SourceAppName;
        IsPlaying = media.IsPlaying;
        IsPaused = !media.IsPlaying && media.HasContent;
        IsLive = media.IsLive;

        Duration = media.Duration;
        DurationText = FormatTime(media.Duration);

        CanPlayPause = media.IsPlaying ? media.Capabilities.IsPauseEnabled : media.Capabilities.IsPlayEnabled;
        if (!CanPlayPause && media.HasContent)
        {
            CanPlayPause = media.Capabilities.IsPlayEnabled || media.Capabilities.IsPauseEnabled;
        }
        CanNext = media.Capabilities.IsNextEnabled;
        CanPrevious = media.Capabilities.IsPreviousEnabled;
        CanStop = media.Capabilities.IsStopEnabled;
        CanSeek = media.Capabilities.IsPlaybackPositionEnabled && !media.IsLive && media.Duration > TimeSpan.Zero;
        ShowShuffle = media.Capabilities.IsShuffleEnabled;
        IsShuffleActive = media.IsShuffleActive;
        ShowRepeat = media.Capabilities.IsRepeatEnabled;
        RepeatMode = media.RepeatMode;

        UpdateAccentColor();
        UpdateInterpolatedPosition();
        OnPropertyChanged(nameof(TrayTooltip));
    }

    private void UpdateAccentColor()
    {
        AccentColor = _settingsService.Current.AccentMode == AccentColorMode.White
            ? Colors.White
            : _currentMedia.AccentColor;
    }

    private void UpdateInterpolatedPosition()
    {
        var pos = _currentMedia.Position;
        if (_currentMedia.IsPlaying && _currentMedia.PlaybackRate > 0)
        {
            var elapsed = DateTimeOffset.UtcNow - _currentMedia.LastTimelineUpdate;
            if (elapsed > TimeSpan.Zero && elapsed < TimeSpan.FromHours(1))
            {
                pos += TimeSpan.FromTicks((long)(elapsed.Ticks * _currentMedia.PlaybackRate));
            }
        }

        if (_currentMedia.Duration > TimeSpan.Zero && pos > _currentMedia.Duration)
        {
            pos = _currentMedia.Duration;
        }
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;

        Position = pos;
        PositionText = FormatTime(pos);
        ProgressRatio = _currentMedia.Duration > TimeSpan.Zero
            ? Math.Clamp(pos.TotalSeconds / _currentMedia.Duration.TotalSeconds, 0.0, 1.0)
            : 0.0;

        UpdateCurrentLyric(pos);
    }

    private void AutoExpand()
    {
        if (!CanShowIsland()) return;

        TransitionTo(IslandState.Expanded);
        _autoExpandTimer.Stop();
        _autoExpandTimer.Interval = TimeSpan.FromSeconds(_settingsService.Current.AutoExpandSeconds);
        _autoExpandTimer.Start();
    }

    private void StartPauseHideTimer()
    {
        _pauseHideTimer.Stop();
        _pauseHideTimer.Interval = TimeSpan.FromSeconds(_settingsService.Current.HideAfterPausedSeconds);
        _pauseHideTimer.Start();
    }

    public void OnMouseEnter()
    {
        _isMouseOver = true;
        _hoverLeaveTimer.Stop();
        if (State == IslandState.Compact)
        {
            TransitionTo(IslandState.Expanded);
        }
    }

    public void OnMouseLeave()
    {
        _isMouseOver = false;
        if (State == IslandState.Expanded)
        {
            _hoverLeaveTimer.Stop();
            _hoverLeaveTimer.Start();
        }
    }

    public void CollapseImmediately()
    {
        _autoExpandTimer.Stop();
        _hoverLeaveTimer.Stop();
        if (State == IslandState.Expanded)
        {
            TransitionTo(_currentMedia.HasContent ? IslandState.Compact : IslandState.Hidden);
        }
    }

    public void ShowNow()
    {
        _snoozeUntil = null;
        IsManuallyDisabled = false;
        AppLogger.Info($"ShowNow called (HasContent={_currentMedia.HasContent}, Status={_currentMedia.Status}, Title='{_currentMedia.Title}').");
        if (_currentMedia.HasContent)
        {
            AutoExpand();
        }
        else
        {
            // Flash briefly even if nothing is playing (e.g. second-instance launch)
            Title = "No media playing";
            TransitionTo(IslandState.Compact);
            _pauseHideTimer.Stop();
            _pauseHideTimer.Interval = TimeSpan.FromSeconds(3.0);
            _pauseHideTimer.Start();
        }
    }

    public void ToggleIsland()
    {
        if (State == IslandState.Hidden)
        {
            ShowNow();
        }
        else
        {
            _autoExpandTimer.Stop();
            _hoverLeaveTimer.Stop();
            TransitionTo(IslandState.Hidden);
        }
    }

    public void HideForOneHour()
    {
        _snoozeUntil = DateTimeOffset.UtcNow.AddHours(1);
        TransitionTo(IslandState.Hidden);
    }

    public void ToggleManuallyDisabled()
    {
        IsManuallyDisabled = !IsManuallyDisabled;
        if (IsManuallyDisabled)
        {
            TransitionTo(IslandState.Hidden);
        }
        else if (_currentMedia.HasContent && _currentMedia.IsPlaying)
        {
            AutoExpand();
        }
    }

    private bool CanShowIsland()
    {
        if (IsManuallyDisabled) return false;
        if (_snoozeUntil.HasValue && DateTimeOffset.UtcNow < _snoozeUntil.Value) return false;
        if (_settingsService.Current.HideInFullscreen && FullscreenDetector.IsFullscreenAppActive()) return false;
        return true;
    }

    private void EvaluateVisibilityRules()
    {
        if (State != IslandState.Hidden && !CanShowIsland())
        {
            TransitionTo(IslandState.Hidden);
        }
        else if (State == IslandState.Hidden && _currentMedia.IsPlaying && CanShowIsland())
        {
            TransitionTo(IslandState.Compact);
        }

        if (_currentMedia.HasContent && _settingsService.Current.HideInFullscreen)
        {
            if (!_fullscreenTimer.IsEnabled) _fullscreenTimer.Start();
        }
        else
        {
            _fullscreenTimer.Stop();
        }
    }

    private void TransitionTo(IslandState target)
    {
        if (State == target) return;
        State = target;
        UpdateProgressTimer();
        UpdateVisualizerState();
    }

    private void UpdateProgressTimer()
    {
        if (IsPlaying && State == IslandState.Expanded)
        {
            if (!_progressTimer.IsEnabled) _progressTimer.Start();
        }
        else
        {
            _progressTimer.Stop();
        }
    }

    private void UpdateVisualizerState()
    {
        if (IsPlaying && State != IslandState.Hidden && _settingsService.Current.EnableVisualizer)
        {
            _visualizerService.Start();
        }
        else
        {
            _visualizerService.Stop();
        }
    }

    private void OnVisualizerBandsUpdated(float[] bands, float overall)
    {
        if (_disposed) return;
        _ = _dispatcher.BeginInvoke(DispatcherPriority.Render, () =>
        {
            VisualizerBands = bands;
            OverallAudioLevel = overall;
        });
    }

    private async Task FetchLyricsAsync(MediaInfo media)
    {
        _lyricsCts?.Cancel();
        _lyricsCts?.Dispose();
        _lyricsCts = new CancellationTokenSource();
        var ct = _lyricsCts.Token;

        ClearLyrics();

        var lines = await _lyricsService.GetLyricsAsync(media.Artist, media.Title, media.Album, media.Duration, ct);
        if (ct.IsCancellationRequested) return;

        _lyricLines = lines;
        HasLyrics = lines.Count > 0;
        if (HasLyrics)
        {
            UpdateCurrentLyric(Position);
        }
    }

    private void ClearLyrics()
    {
        _lyricLines = [];
        _lastLyricIndex = -1;
        HasLyrics = false;
        CurrentLyricLine = string.Empty;
        NextLyricLine = string.Empty;
    }

    private void UpdateCurrentLyric(TimeSpan pos)
    {
        if (!HasLyrics || _lyricLines.Count == 0) return;

        int idx = LyricsService.FindCurrentLineIndex(_lyricLines, pos);
        if (idx == _lastLyricIndex) return;
        _lastLyricIndex = idx;

        CurrentLyricLine = idx >= 0 ? _lyricLines[idx].Text : string.Empty;
        NextLyricLine = idx + 1 < _lyricLines.Count ? _lyricLines[idx + 1].Text : string.Empty;
    }

    [RelayCommand]
    private Task TogglePlayPauseAsync() => _controlService.TogglePlayPauseAsync();

    [RelayCommand]
    private Task NextAsync() => _controlService.NextAsync();

    [RelayCommand]
    private Task PreviousAsync() => _controlService.PreviousAsync();

    [RelayCommand]
    private Task StopAsync() => _controlService.StopAsync();

    [RelayCommand]
    private Task ToggleShuffleAsync() => _controlService.SetShuffleAsync(!IsShuffleActive);

    [RelayCommand]
    private Task CycleRepeatAsync() => _controlService.CycleRepeatAsync(RepeatMode);

    [RelayCommand]
    private void ToggleLyrics() => ShowLyrics = !ShowLyrics;

    public Task SeekToRatioAsync(double ratio)
    {
        if (!CanSeek || Duration <= TimeSpan.Zero) return Task.CompletedTask;
        var target = TimeSpan.FromSeconds(Duration.TotalSeconds * Math.Clamp(ratio, 0.0, 1.0));
        Position = target;
        PositionText = FormatTime(target);
        ProgressRatio = ratio;
        return _controlService.SeekAsync(target);
    }

    private static string FormatTime(TimeSpan ts)
    {
        if (ts < TimeSpan.Zero) ts = TimeSpan.Zero;
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{(int)ts.TotalMinutes}:{ts.Seconds:D2}";
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _autoExpandTimer.Stop();
        _hoverLeaveTimer.Stop();
        _pauseHideTimer.Stop();
        _progressTimer.Stop();
        _fullscreenTimer.Stop();

        _lyricsCts?.Cancel();
        _lyricsCts?.Dispose();

        _sessionService.MediaChanged -= OnMediaChanged;
        _sessionService.PlaybackChanged -= OnPlaybackChanged;
        _sessionService.TimelineChanged -= OnTimelineChanged;
        _visualizerService.BandsUpdated -= OnVisualizerBandsUpdated;
        _settingsService.SettingsChanged -= OnSettingsChanged;
    }
}
