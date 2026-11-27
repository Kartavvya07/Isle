using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using MusicIsland.Models;

namespace MusicIsland.Services;

public sealed class SettingsService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _settingsPath;
    private readonly object _saveLock = new();
    private System.Threading.Timer? _debounceTimer;
    private bool _disposed;

    public AppSettings Current { get; private set; }

    public event EventHandler<AppSettings>? SettingsChanged;

    public SettingsService()
    {
        _settingsPath = Path.Combine(AppLogger.LogDirectory, "settings.json");
        Current = Load();
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    Sanitize(loaded);
                    return loaded;
                }
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error("Failed to load settings.json; using defaults.", ex);
        }

        return new AppSettings();
    }

    public void Update(Action<AppSettings> mutate, bool immediateSave = false)
    {
        mutate(Current);
        Sanitize(Current);
        SettingsChanged?.Invoke(this, Current);

        if (immediateSave)
        {
            SaveNow();
        }
        else
        {
            ScheduleSave();
        }
    }

    private void ScheduleSave()
    {
        lock (_saveLock)
        {
            if (_disposed) return;
            _debounceTimer?.Dispose();
            _debounceTimer = new System.Threading.Timer(_ => SaveNow(), null, 350, Timeout.Infinite);
        }
    }

    public void SaveNow()
    {
        try
        {
            string json;
            lock (_saveLock)
            {
                json = JsonSerializer.Serialize(Current, JsonOptions);
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_settingsPath)!);
            File.WriteAllText(_settingsPath, json);
        }
        catch (Exception ex)
        {
            AppLogger.Error("Failed to save settings.json.", ex);
        }
    }

    private static void Sanitize(AppSettings settings)
    {
        settings.AutoExpandSeconds = Math.Clamp(settings.AutoExpandSeconds, 1.0, 30.0);
        settings.HideAfterPausedSeconds = Math.Clamp(settings.HideAfterPausedSeconds, 2.0, 600.0);
        settings.TopMargin = Math.Clamp(settings.TopMargin, 0.0, 200.0);
        if (settings.MonitorIndex < 0) settings.MonitorIndex = 0;
        settings.ExcludedApps ??= string.Empty;
    }

    public void Dispose()
    {
        lock (_saveLock)
        {
            if (_disposed) return;
            _disposed = true;
            _debounceTimer?.Dispose();
            _debounceTimer = null;
        }
    }
}
