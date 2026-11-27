namespace MusicIsland.Models;

public enum MonitorSelectionMode
{
    Primary,
    Cursor,
    Specific
}

public enum AccentColorMode
{
    AlbumColor,
    White
}

public sealed class AppSettings
{
    public double AutoExpandSeconds { get; set; } = 4.0;
    public double HideAfterPausedSeconds { get; set; } = 30.0;
    public MonitorSelectionMode MonitorMode { get; set; } = MonitorSelectionMode.Primary;
    public int MonitorIndex { get; set; } = 0;
    public double TopMargin { get; set; } = 8.0;
    public bool EnableVisualizer { get; set; } = true;
    public bool EnableLyrics { get; set; } = true;
    public bool HideInFullscreen { get; set; } = true;
    public bool StartWithWindows { get; set; } = false;
    public string ExcludedApps { get; set; } = string.Empty;
    public AccentColorMode AccentMode { get; set; } = AccentColorMode.AlbumColor;

    public AppSettings Clone() => (AppSettings)MemberwiseClone();
}
