using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MusicIsland.Models;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace MusicIsland.Services;

/// <summary>
/// Wraps Windows System Media Transport Controls (SMTC).
/// This is the only class in the solution that references WinRT SMTC types.
/// </summary>
public sealed class MediaSessionService : IDisposable
{
    private readonly Dispatcher _dispatcher;
    private readonly SettingsService _settingsService;
    private readonly Dictionary<string, DateTimeOffset> _lastPlayingTimestamps = new(StringComparer.OrdinalIgnoreCase);

    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _activeSession;
    private string _activeSessionId = string.Empty;
    private string _lastArtKey = string.Empty;
    private BitmapSource? _cachedArt;
    private Color _cachedAccent = Colors.White;

    private CancellationTokenSource? _debounceCts;
    private CancellationTokenSource? _artCts;
    private bool _disposed;

    public MediaInfo CurrentMedia { get; private set; } = new();

    public event EventHandler<MediaInfo>? MediaChanged;
    public event EventHandler<MediaInfo>? PlaybackChanged;
    public event EventHandler<MediaInfo>? TimelineChanged;

    public MediaSessionService(Dispatcher dispatcher, SettingsService settingsService)
    {
        _dispatcher = dispatcher;
        _settingsService = settingsService;
    }

    public async Task InitializeAsync()
    {
        try
        {
            CleanupManager();

            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_manager is null) return;

            _manager.SessionsChanged += OnSessionsChanged;
            _manager.CurrentSessionChanged += OnCurrentSessionChanged;

            await RefreshActiveSessionAsync();
        }
        catch (Exception ex)
        {
            AppLogger.Error("Failed to initialize SMTC session manager.", ex);
        }
    }

    public Task ReinitializeAsync() => InitializeAsync();

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        _ = _dispatcher.InvokeAsync(async () => await RefreshActiveSessionAsync());
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        _ = _dispatcher.InvokeAsync(async () => await RefreshActiveSessionAsync());
    }

    private async Task RefreshActiveSessionAsync()
    {
        if (_disposed || _manager is null) return;

        try
        {
            var sessions = _manager.GetSessions();
            var excluded = ParseExcludedApps(_settingsService.Current.ExcludedApps);

            var candidates = new List<(GlobalSystemMediaTransportControlsSession Session, PlaybackStatus Status, bool HasTitleOrArtist)>();

            foreach (var session in sessions)
            {
                try
                {
                    var appId = session.SourceAppUserModelId ?? string.Empty;
                    if (IsExcluded(appId, excluded)) continue;

                    var playback = session.GetPlaybackInfo();
                    var status = MapStatus(playback?.PlaybackStatus);
                    var props = await session.TryGetMediaPropertiesAsync();
                    bool hasText = !string.IsNullOrWhiteSpace(props?.Title) || !string.IsNullOrWhiteSpace(props?.Artist);

                    if (status == PlaybackStatus.Playing && !_lastPlayingTimestamps.ContainsKey(appId))
                    {
                        _lastPlayingTimestamps[appId] = DateTimeOffset.UtcNow;
                    }

                    candidates.Add((session, status, hasText));
                }
                catch
                {
                    // Session may have closed mid-enumeration.
                }
            }

            // Ignore sessions where both title and artist are empty unless that's the only session.
            var meaningful = candidates.Where(c => c.HasTitleOrArtist).ToList();
            if (meaningful.Count > 0)
            {
                candidates = meaningful;
            }

            GlobalSystemMediaTransportControlsSession? chosen = null;

            // 1. Prefer Playing sessions, most recently started first
            var playing = candidates.Where(c => c.Status == PlaybackStatus.Playing).ToList();
            if (playing.Count > 0)
            {
                chosen = playing
                    .OrderByDescending(c => _lastPlayingTimestamps.GetValueOrDefault(c.Session.SourceAppUserModelId ?? string.Empty, DateTimeOffset.MinValue))
                    .First().Session;
            }
            else if (!string.IsNullOrEmpty(_activeSessionId))
            {
                // 2. Keep showing the last session as paused until it disappears
                chosen = candidates.FirstOrDefault(c =>
                    string.Equals(c.Session.SourceAppUserModelId, _activeSessionId, StringComparison.OrdinalIgnoreCase)).Session;
            }

            chosen ??= candidates.FirstOrDefault().Session;

            if (chosen is null)
            {
                DetachActiveSession();
                CurrentMedia = new MediaInfo();
                MediaChanged?.Invoke(this, CurrentMedia);
                return;
            }

            bool sessionSwitched = _activeSession is null ||
                !string.Equals(_activeSessionId, chosen.SourceAppUserModelId, StringComparison.OrdinalIgnoreCase);

            if (sessionSwitched)
            {
                AttachSession(chosen);
            }

            await UpdateAllFromSessionAsync(chosen, isTrackOrSessionChange: sessionSwitched);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Error refreshing SMTC active session.", ex);
        }
    }

    private void AttachSession(GlobalSystemMediaTransportControlsSession session)
    {
        DetachActiveSession();

        _activeSession = session;
        _activeSessionId = session.SourceAppUserModelId ?? string.Empty;

        _activeSession.MediaPropertiesChanged += OnMediaPropertiesChanged;
        _activeSession.PlaybackInfoChanged += OnPlaybackInfoChanged;
        _activeSession.TimelinePropertiesChanged += OnTimelinePropertiesChanged;
    }

    private void DetachActiveSession()
    {
        if (_activeSession is not null)
        {
            try
            {
                _activeSession.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                _activeSession.PlaybackInfoChanged -= OnPlaybackInfoChanged;
                _activeSession.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
            }
            catch
            {
                // Ignore if already disposed
            }
            _activeSession = null;
        }
        _activeSessionId = string.Empty;
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args)
    {
        _ = _dispatcher.InvokeAsync(async () =>
        {
            if (_disposed || sender != _activeSession) return;
            await DebounceMediaUpdateAsync(sender);
        });
    }

    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args)
    {
        _ = _dispatcher.InvokeAsync(async () =>
        {
            if (_disposed || sender != _activeSession) return;

            try
            {
                var info = sender.GetPlaybackInfo();
                var newStatus = MapStatus(info?.PlaybackStatus);
                if (newStatus == PlaybackStatus.Playing && CurrentMedia.Status != PlaybackStatus.Playing)
                {
                    _lastPlayingTimestamps[_activeSessionId] = DateTimeOffset.UtcNow;
                }

                // If active session paused, check if another session is playing
                if (newStatus != PlaybackStatus.Playing)
                {
                    await RefreshActiveSessionAsync();
                    return;
                }

                CurrentMedia = CurrentMedia with
                {
                    Status = newStatus,
                    PlaybackRate = info?.PlaybackRate ?? 1.0,
                    IsShuffleActive = info?.IsShuffleActive ?? false,
                    RepeatMode = MapRepeatMode(info?.AutoRepeatMode),
                    Capabilities = MapCapabilities(info?.Controls)
                };

                PlaybackChanged?.Invoke(this, CurrentMedia);
            }
            catch (Exception ex)
            {
                AppLogger.Warn($"PlaybackInfoChanged error: {ex.Message}");
            }
        });
    }

    private void OnTimelinePropertiesChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args)
    {
        _ = _dispatcher.InvokeAsync(() =>
        {
            if (_disposed || sender != _activeSession) return;

            try
            {
                var timeline = sender.GetTimelineProperties();
                if (timeline is null) return;

                CurrentMedia = CurrentMedia with
                {
                    Position = timeline.Position,
                    Duration = timeline.EndTime > timeline.StartTime ? timeline.EndTime - timeline.StartTime : TimeSpan.Zero,
                    LastTimelineUpdate = timeline.LastUpdatedTime == default ? DateTimeOffset.UtcNow : timeline.LastUpdatedTime
                };

                TimelineChanged?.Invoke(this, CurrentMedia);
            }
            catch (Exception ex)
            {
                AppLogger.Warn($"TimelinePropertiesChanged error: {ex.Message}");
            }
        });
    }

    private async Task DebounceMediaUpdateAsync(GlobalSystemMediaTransportControlsSession session)
    {
        _debounceCts?.Cancel();
        _debounceCts?.Dispose();
        _debounceCts = new CancellationTokenSource();
        var token = _debounceCts.Token;

        try
        {
            await Task.Delay(100, token);
            if (!token.IsCancellationRequested && session == _activeSession)
            {
                await UpdateAllFromSessionAsync(session, isTrackOrSessionChange: true);
            }
        }
        catch (OperationCanceledException)
        {
            // Rapid track skipping debounced
        }
    }

    private async Task UpdateAllFromSessionAsync(GlobalSystemMediaTransportControlsSession session, bool isTrackOrSessionChange)
    {
        try
        {
            var props = await session.TryGetMediaPropertiesAsync();
            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();

            var appId = session.SourceAppUserModelId ?? string.Empty;
            var title = props?.Title ?? string.Empty;
            var artist = props?.Artist ?? string.Empty;
            var album = props?.AlbumTitle ?? string.Empty;
            var artKey = $"{appId}|{title}|{artist}|{album}";

            var status = MapStatus(playback?.PlaybackStatus);
            var duration = timeline is not null && timeline.EndTime > timeline.StartTime
                ? timeline.EndTime - timeline.StartTime
                : TimeSpan.Zero;

            bool artKeyChanged = !string.Equals(artKey, _lastArtKey, StringComparison.Ordinal);
            if (artKeyChanged)
            {
                _lastArtKey = artKey;
                _cachedArt = null;
                _cachedAccent = Colors.White;
            }

            CurrentMedia = new MediaInfo
            {
                SessionId = appId,
                Title = title,
                Artist = artist,
                Album = album,
                AlbumArt = _cachedArt,
                AccentColor = _cachedAccent,
                Status = status,
                Position = timeline?.Position ?? TimeSpan.Zero,
                Duration = duration,
                LastTimelineUpdate = timeline?.LastUpdatedTime == default || timeline is null
                    ? DateTimeOffset.UtcNow
                    : timeline.LastUpdatedTime,
                PlaybackRate = playback?.PlaybackRate ?? 1.0,
                SourceAppId = appId,
                SourceAppName = MapFriendlyAppName(appId),
                Capabilities = MapCapabilities(playback?.Controls),
                IsShuffleActive = playback?.IsShuffleActive ?? false,
                RepeatMode = MapRepeatMode(playback?.AutoRepeatMode)
            };

            if (isTrackOrSessionChange)
            {
                MediaChanged?.Invoke(this, CurrentMedia);
            }
            else
            {
                PlaybackChanged?.Invoke(this, CurrentMedia);
            }

            if (artKeyChanged && props?.Thumbnail is not null)
            {
                _ = LoadAlbumArtAsync(props.Thumbnail, artKey);
            }
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Failed to read media properties: {ex.Message}");
        }
    }

    private async Task LoadAlbumArtAsync(IRandomAccessStreamReference thumbnailRef, string expectedArtKey)
    {
        _artCts?.Cancel();
        _artCts?.Dispose();
        _artCts = new CancellationTokenSource();
        var ct = _artCts.Token;

        try
        {
            using var stream = await thumbnailRef.OpenReadAsync();
            if (ct.IsCancellationRequested || stream is null || stream.Size == 0) return;

            var bytes = new byte[stream.Size];
            using (var reader = new DataReader(stream))
            {
                await reader.LoadAsync((uint)stream.Size);
                reader.ReadBytes(bytes);
            }

            if (ct.IsCancellationRequested) return;

            await _dispatcher.InvokeAsync(() =>
            {
                if (ct.IsCancellationRequested || !string.Equals(_lastArtKey, expectedArtKey, StringComparison.Ordinal))
                    return;

                try
                {
                    using var ms = new MemoryStream(bytes);
                    var bitmap = new BitmapImage();
                    bitmap.BeginInit();
                    bitmap.CacheOption = BitmapCacheOption.OnLoad;
                    bitmap.StreamSource = ms;
                    bitmap.EndInit();
                    bitmap.Freeze();

                    var accent = ComputeAverageColor(bitmap);
                    _cachedArt = bitmap;
                    _cachedAccent = accent;

                    CurrentMedia = CurrentMedia with
                    {
                        AlbumArt = bitmap,
                        AccentColor = accent
                    };

                    PlaybackChanged?.Invoke(this, CurrentMedia);
                }
                catch (Exception ex)
                {
                    AppLogger.Warn($"Failed to decode album art: {ex.Message}");
                }
            });
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Failed to open album art stream: {ex.Message}");
        }
    }

    private static Color ComputeAverageColor(BitmapSource source)
    {
        try
        {
            double scaleX = 16.0 / Math.Max(1, source.PixelWidth);
            double scaleY = 16.0 / Math.Max(1, source.PixelHeight);
            var scaled = new TransformedBitmap(source, new ScaleTransform(scaleX, scaleY));
            var converted = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);

            int width = converted.PixelWidth;
            int height = converted.PixelHeight;
            int stride = width * 4;
            var pixels = new byte[height * stride];
            converted.CopyPixels(pixels, stride, 0);

            long rSum = 0, gSum = 0, bSum = 0, count = 0;
            for (int i = 0; i < pixels.Length; i += 4)
            {
                byte b = pixels[i];
                byte g = pixels[i + 1];
                byte r = pixels[i + 2];
                byte a = pixels[i + 3];
                if (a < 32) continue;

                rSum += r;
                gSum += g;
                bSum += b;
                count++;
            }

            if (count == 0) return Colors.White;

            byte avgR = (byte)(rSum / count);
            byte avgG = (byte)(gSum / count);
            byte avgB = (byte)(bSum / count);

            // Boost brightness slightly so dark album art still produces a visible accent
            var max = Math.Max(avgR, Math.Max(avgG, avgB));
            if (max > 0 && max < 130)
            {
                double boost = 130.0 / max;
                avgR = (byte)Math.Min(255, avgR * boost);
                avgG = (byte)Math.Min(255, avgG * boost);
                avgB = (byte)Math.Min(255, avgB * boost);
            }

            return Color.FromRgb(avgR, avgG, avgB);
        }
        catch
        {
            return Colors.White;
        }
    }

    // --- Control forwarding (keeps WinRT SMTC types encapsulated here) ---

    public async Task<bool> TryTogglePlayPauseAsync()
    {
        if (_activeSession is null) return false;
        try { return await _activeSession.TryTogglePlayPauseAsync(); }
        catch (Exception ex) { AppLogger.Warn($"TryTogglePlayPauseAsync failed: {ex.Message}"); return false; }
    }

    public async Task<bool> TrySkipNextAsync()
    {
        if (_activeSession is null) return false;
        try { return await _activeSession.TrySkipNextAsync(); }
        catch (Exception ex) { AppLogger.Warn($"TrySkipNextAsync failed: {ex.Message}"); return false; }
    }

    public async Task<bool> TrySkipPreviousAsync()
    {
        if (_activeSession is null) return false;
        try { return await _activeSession.TrySkipPreviousAsync(); }
        catch (Exception ex) { AppLogger.Warn($"TrySkipPreviousAsync failed: {ex.Message}"); return false; }
    }

    public async Task<bool> TryStopAsync()
    {
        if (_activeSession is null) return false;
        try { return await _activeSession.TryStopAsync(); }
        catch (Exception ex) { AppLogger.Warn($"TryStopAsync failed: {ex.Message}"); return false; }
    }

    public async Task<bool> TrySeekAsync(TimeSpan position)
    {
        if (_activeSession is null) return false;
        try { return await _activeSession.TryChangePlaybackPositionAsync(position.Ticks); }
        catch (Exception ex) { AppLogger.Warn($"TryChangePlaybackPositionAsync failed: {ex.Message}"); return false; }
    }

    public async Task<bool> TryChangeShuffleAsync(bool active)
    {
        if (_activeSession is null) return false;
        try { return await _activeSession.TryChangeShuffleActiveAsync(active); }
        catch (Exception ex) { AppLogger.Warn($"TryChangeShuffleActiveAsync failed: {ex.Message}"); return false; }
    }

    public async Task<bool> TryChangeRepeatModeAsync(RepeatMode mode)
    {
        if (_activeSession is null) return false;
        try
        {
            var winRtMode = mode switch
            {
                RepeatMode.Track => MediaPlaybackAutoRepeatMode.Track,
                RepeatMode.List => MediaPlaybackAutoRepeatMode.List,
                _ => MediaPlaybackAutoRepeatMode.None
            };
            return await _activeSession.TryChangeAutoRepeatModeAsync(winRtMode);
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"TryChangeAutoRepeatModeAsync failed: {ex.Message}");
            return false;
        }
    }

    private static PlaybackStatus MapStatus(GlobalSystemMediaTransportControlsSessionPlaybackStatus? status) =>
        status switch
        {
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => PlaybackStatus.Playing,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => PlaybackStatus.Paused,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped => PlaybackStatus.Stopped,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing => PlaybackStatus.Changing,
            GlobalSystemMediaTransportControlsSessionPlaybackStatus.Opened => PlaybackStatus.Opened,
            _ => PlaybackStatus.Closed
        };

    private static RepeatMode MapRepeatMode(MediaPlaybackAutoRepeatMode? mode) =>
        mode switch
        {
            MediaPlaybackAutoRepeatMode.Track => RepeatMode.Track,
            MediaPlaybackAutoRepeatMode.List => RepeatMode.List,
            _ => RepeatMode.None
        };

    private static MediaCapabilities MapCapabilities(GlobalSystemMediaTransportControlsSessionPlaybackControls? controls)
    {
        if (controls is null) return MediaCapabilities.Empty;
        return new MediaCapabilities
        {
            IsPlayEnabled = controls.IsPlayEnabled,
            IsPauseEnabled = controls.IsPauseEnabled,
            IsNextEnabled = controls.IsNextEnabled,
            IsPreviousEnabled = controls.IsPreviousEnabled,
            IsStopEnabled = controls.IsStopEnabled,
            IsPlaybackPositionEnabled = controls.IsPlaybackPositionEnabled,
            IsShuffleEnabled = controls.IsShuffleEnabled,
            IsRepeatEnabled = controls.IsRepeatEnabled
        };
    }

    private static string MapFriendlyAppName(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return string.Empty;

        var lower = appId.ToLowerInvariant();
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("chrome")) return "Chrome";
        if (lower.Contains("msedge")) return "Edge";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("vlc")) return "VLC";
        if (lower.Contains("music.ui") || lower.Contains("zunemusic")) return "Media Player";
        if (lower.Contains("applemusic") || lower.Contains("apple.music")) return "Apple Music";
        if (lower.Contains("tidal")) return "Tidal";
        if (lower.Contains("foobar2000")) return "foobar2000";
        if (lower.Contains("brave")) return "Brave";
        if (lower.Contains("opera")) return "Opera";

        var clean = appId.Replace(".exe", "", StringComparison.OrdinalIgnoreCase);
        int bang = clean.IndexOf('!');
        if (bang > 0) clean = clean[..bang];
        return clean;
    }

    private static string[] ParseExcludedApps(string raw) =>
        string.IsNullOrWhiteSpace(raw)
            ? []
            : raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool IsExcluded(string appId, string[] excluded) =>
        excluded.Any(sub => appId.Contains(sub, StringComparison.OrdinalIgnoreCase));

    private void CleanupManager()
    {
        DetachActiveSession();
        if (_manager is not null)
        {
            try
            {
                _manager.SessionsChanged -= OnSessionsChanged;
                _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
            }
            catch
            {
                // Ignore
            }
            _manager = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _debounceCts?.Cancel();
        _debounceCts?.Dispose();
        _artCts?.Cancel();
        _artCts?.Dispose();
        CleanupManager();
    }
}
