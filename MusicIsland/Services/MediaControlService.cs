using MusicIsland.Models;

namespace MusicIsland.Services;

public sealed class MediaControlService
{
    private readonly MediaSessionService _sessionService;

    public MediaControlService(MediaSessionService sessionService)
    {
        _sessionService = sessionService;
    }

    public Task<bool> TogglePlayPauseAsync() => _sessionService.TryTogglePlayPauseAsync();
    public Task<bool> NextAsync() => _sessionService.TrySkipNextAsync();
    public Task<bool> PreviousAsync() => _sessionService.TrySkipPreviousAsync();
    public Task<bool> StopAsync() => _sessionService.TryStopAsync();
    public Task<bool> SeekAsync(TimeSpan position) => _sessionService.TrySeekAsync(position);
    public Task<bool> SetShuffleAsync(bool active) => _sessionService.TryChangeShuffleAsync(active);

    public Task<bool> CycleRepeatAsync(RepeatMode current)
    {
        var next = current switch
        {
            RepeatMode.None => RepeatMode.List,
            RepeatMode.List => RepeatMode.Track,
            _ => RepeatMode.None
        };
        return _sessionService.TryChangeRepeatModeAsync(next);
    }
}
