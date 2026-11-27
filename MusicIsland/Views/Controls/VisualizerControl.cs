using System.Windows;
using System.Windows.Media;

namespace MusicIsland.Views.Controls;

public sealed class VisualizerControl : FrameworkElement
{
    public static readonly DependencyProperty BandsProperty = DependencyProperty.Register(
        nameof(Bands), typeof(float[]), typeof(VisualizerControl),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty OverallLevelProperty = DependencyProperty.Register(
        nameof(OverallLevel), typeof(float), typeof(VisualizerControl),
        new FrameworkPropertyMetadata(0f, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsMiniModeProperty = DependencyProperty.Register(
        nameof(IsMiniMode), typeof(bool), typeof(VisualizerControl),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsPlayingProperty = DependencyProperty.Register(
        nameof(IsPlaying), typeof(bool), typeof(VisualizerControl),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(VisualizerControl),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public float[]? Bands
    {
        get => (float[]?)GetValue(BandsProperty);
        set => SetValue(BandsProperty, value);
    }

    public float OverallLevel
    {
        get => (float)GetValue(OverallLevelProperty);
        set => SetValue(OverallLevelProperty, value);
    }

    public bool IsMiniMode
    {
        get => (bool)GetValue(IsMiniModeProperty);
        set => SetValue(IsMiniModeProperty, value);
    }

    public bool IsPlaying
    {
        get => (bool)GetValue(IsPlayingProperty);
        set => SetValue(IsPlayingProperty, value);
    }

    public Brush AccentBrush
    {
        get => (Brush)GetValue(AccentBrushProperty);
        set => SetValue(AccentBrushProperty, value);
    }

    private static readonly double[] MiniBarFallback = [0.65, 1.0, 0.8, 0.55];

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        var brush = AccentBrush ?? Brushes.White;
        var bands = Bands;

        if (IsMiniMode)
        {
            const int count = 4;
            double gap = 2.0;
            double barWidth = Math.Max(2.0, (w - gap * (count - 1)) / count);

            for (int i = 0; i < count; i++)
            {
                double val = 0.16;
                if (IsPlaying)
                {
                    if (bands is not null && bands.Length >= 24)
                    {
                        int bandIdx = Math.Clamp((i + 1) * bands.Length / (count + 2), 0, bands.Length - 1);
                        val = Math.Clamp(Math.Max(bands[bandIdx], OverallLevel * MiniBarFallback[i] * 0.6), 0.16, 1.0);
                    }
                    else
                    {
                        val = Math.Clamp(Math.Max(0.18, OverallLevel) * MiniBarFallback[i], 0.16, 1.0);
                    }
                }

                double barH = Math.Max(3.0, h * val);
                double x = i * (barWidth + gap);
                double y = (h - barH) / 2.0;
                dc.DrawRoundedRectangle(brush, null, new Rect(x, y, barWidth, barH), barWidth / 2, barWidth / 2);
            }
            return;
        }

        int barCount = bands?.Length ?? 36;
        if (barCount <= 0) return;

        // Crisp thin mirrored waveform bars centered horizontally
        const double maxBarWidth = 3.5;
        double fullGap = 4.0;
        double fullBarWidth = Math.Min(maxBarWidth, Math.Max(2.0, (w - fullGap * (barCount - 1)) / barCount));
        double totalContentWidth = barCount * fullBarWidth + (barCount - 1) * fullGap;
        double startX = Math.Max(0, (w - totalContentWidth) / 2.0);

        for (int i = 0; i < barCount; i++)
        {
            float raw = bands is not null && i < bands.Length ? bands[i] : 0f;
            double val = IsPlaying ? Math.Clamp(raw, 0.10, 1.0) : 0.10;
            double barH = Math.Max(2.5, h * val);
            double x = startX + i * (fullBarWidth + fullGap);
            double y = (h - barH) / 2.0; // Mirrored vertically from center
            dc.DrawRoundedRectangle(brush, null, new Rect(x, y, fullBarWidth, barH), fullBarWidth / 2, fullBarWidth / 2);
        }
    }
}
