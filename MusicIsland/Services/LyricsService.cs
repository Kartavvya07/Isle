using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MusicIsland.Services;

public sealed record LyricLine(TimeSpan Timestamp, string Text);

public sealed partial class LyricsService : IDisposable
{
    private readonly HttpClient _httpClient;
    private readonly ConcurrentDictionary<string, IReadOnlyList<LyricLine>> _cache = new();

    [GeneratedRegex(@"\[(\d{1,3}):(\d{2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled)]
    private static partial Regex TimestampRegex();

    public LyricsService()
    {
        _httpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(5)
        };
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("Isle/1.0 (https://github.com/Kartavvya07/Isle)");
    }

    public async Task<IReadOnlyList<LyricLine>> GetLyricsAsync(
        string artist,
        string title,
        string album,
        TimeSpan duration,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(artist))
            return [];

        var key = $"{artist.Trim().ToLowerInvariant()}|{title.Trim().ToLowerInvariant()}|{album.Trim().ToLowerInvariant()}";
        if (_cache.TryGetValue(key, out var cached))
            return cached;

        try
        {
            var url = $"https://lrclib.net/api/get?artist_name={Uri.EscapeDataString(artist.Trim())}" +
                      $"&track_name={Uri.EscapeDataString(title.Trim())}" +
                      $"&album_name={Uri.EscapeDataString(album.Trim())}";

            if (duration.TotalSeconds >= 1)
            {
                url += $"&duration={(int)Math.Round(duration.TotalSeconds)}";
            }

            using var response = await _httpClient.GetAsync(url, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                CacheResult(key, []);
                return [];
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct).ConfigureAwait(false);

            if (doc.RootElement.TryGetProperty("syncedLyrics", out var syncedProp) &&
                syncedProp.ValueKind == JsonValueKind.String)
            {
                var lrc = syncedProp.GetString();
                if (!string.IsNullOrWhiteSpace(lrc))
                {
                    var parsed = ParseLrc(lrc);
                    CacheResult(key, parsed);
                    return parsed;
                }
            }

            CacheResult(key, []);
            return [];
        }
        catch (OperationCanceledException)
        {
            return [];
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Lyrics lookup failed for '{artist} - {title}': {ex.Message}");
            return [];
        }
    }

    private void CacheResult(string key, IReadOnlyList<LyricLine> lines)
    {
        if (_cache.Count > 200)
        {
            _cache.Clear();
        }
        _cache[key] = lines;
    }

    public static IReadOnlyList<LyricLine> ParseLrc(string lrc)
    {
        var result = new List<LyricLine>();
        var lines = lrc.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        foreach (var rawLine in lines)
        {
            var matches = TimestampRegex().Matches(rawLine);
            if (matches.Count == 0) continue;

            var text = TimestampRegex().Replace(rawLine, string.Empty).Trim();
            foreach (Match match in matches)
            {
                if (!int.TryParse(match.Groups[1].Value, out int min)) continue;
                if (!int.TryParse(match.Groups[2].Value, out int sec)) continue;

                int ms = 0;
                if (match.Groups[3].Success)
                {
                    var frac = match.Groups[3].Value;
                    if (int.TryParse(frac, out int rawFrac))
                    {
                        ms = frac.Length switch
                        {
                            1 => rawFrac * 100,
                            2 => rawFrac * 10,
                            _ => rawFrac
                        };
                    }
                }

                var ts = new TimeSpan(0, 0, min, sec, ms);
                result.Add(new LyricLine(ts, string.IsNullOrEmpty(text) ? "♪" : text));
            }
        }

        result.Sort((a, b) => a.Timestamp.CompareTo(b.Timestamp));
        return result;
    }

    public static int FindCurrentLineIndex(IReadOnlyList<LyricLine> lines, TimeSpan position)
    {
        if (lines.Count == 0) return -1;

        int lo = 0;
        int hi = lines.Count - 1;
        int best = -1;

        while (lo <= hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (lines[mid].Timestamp <= position)
            {
                best = mid;
                lo = mid + 1;
            }
            else
            {
                hi = mid - 1;
            }
        }

        return best;
    }

    public void Dispose()
    {
        _httpClient.Dispose();
    }
}
