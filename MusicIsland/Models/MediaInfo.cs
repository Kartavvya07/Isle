using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace MusicIsland.Models;

public enum PlaybackStatus
{
    Closed,
    Opened,
    Changing,
    Stopped,
    Playing,
    Paused
}

public enum RepeatMode
{
    None,
    Track,
    List
}

public sealed record MediaCapabilities
{
    public bool IsPlayEnabled { get; init; }
    public bool IsPauseEnabled { get; init; }
    public bool IsNextEnabled { get; init; }
    public bool IsPreviousEnabled { get; init; }
    public bool IsStopEnabled { get; init; }
    public bool IsPlaybackPositionEnabled { get; init; }
    public bool IsShuffleEnabled { get; init; }
    public bool IsRepeatEnabled { get; init; }

    public static MediaCapabilities Empty { get; } = new();
}

public sealed record MediaInfo
{
    public string SessionId { get; init; } = string.Empty;
    public string Title { get; init; } = string.Empty;
    public string Artist { get; init; } = string.Empty;
    public string Album { get; init; } = string.Empty;
    public BitmapSource? AlbumArt { get; init; }
    public Color AccentColor { get; init; } = Colors.White;
    public PlaybackStatus Status { get; init; } = PlaybackStatus.Closed;
    public TimeSpan Position { get; init; }
    public TimeSpan Duration { get; init; }
    public DateTimeOffset LastTimelineUpdate { get; init; } = DateTimeOffset.UtcNow;
    public double PlaybackRate { get; init; } = 1.0;
    public string SourceAppId { get; init; } = string.Empty;
    public string SourceAppName { get; init; } = string.Empty;
    public MediaCapabilities Capabilities { get; init; } = MediaCapabilities.Empty;
    public bool IsShuffleActive { get; init; }
    public RepeatMode RepeatMode { get; init; } = RepeatMode.None;

    public bool IsPlaying => Status == PlaybackStatus.Playing;
    public bool IsLive => IsPlaying && Duration <= TimeSpan.Zero;
    public bool HasContent => !string.IsNullOrWhiteSpace(Title) || !string.IsNullOrWhiteSpace(Artist);

    public string TrackKey => $"{SourceAppId}|{Title}|{Artist}|{Album}";
}
