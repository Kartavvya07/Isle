using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace MusicIsland.Views.Controls;

public sealed class SeekBar : FrameworkElement
{
    private bool _isDragging;

    public static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        nameof(Progress), typeof(double), typeof(SeekBar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty AccentBrushProperty = DependencyProperty.Register(
        nameof(AccentBrush), typeof(Brush), typeof(SeekBar),
        new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Progress
    {
        get => (double)GetValue(ProgressProperty);
        set => SetValue(ProgressProperty, value);
    }

    public Brush AccentBrush
    {
        get => (Brush)GetValue(AccentBrushProperty);
        set => SetValue(AccentBrushProperty, value);
    }

    public event EventHandler<double>? SeekRequested;

    public SeekBar()
    {
        Cursor = Cursors.Hand;
        Height = 14;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        // Invisible hit-test area so clicking near the thin bar is easy
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

        double trackHeight = _isDragging || IsMouseOver ? 5.0 : 3.5;
        double trackY = (h - trackHeight) / 2.0;
        double radius = trackHeight / 2.0;

        var trackBrush = new SolidColorBrush(Color.FromArgb(55, 255, 255, 255));
        trackBrush.Freeze();
        dc.DrawRoundedRectangle(trackBrush, null, new Rect(0, trackY, w, trackHeight), radius, radius);

        double ratio = Math.Clamp(Progress, 0.0, 1.0);
        double fillW = w * ratio;
        if (fillW > 0.5)
        {
            var fillBrush = IsEnabled ? (AccentBrush ?? Brushes.White) : trackBrush;
            dc.DrawRoundedRectangle(fillBrush, null, new Rect(0, trackY, fillW, trackHeight), radius, radius);
        }

        if (IsEnabled && (IsMouseOver || _isDragging))
        {
            double thumbR = _isDragging ? 5.5 : 4.5;
            double thumbX = Math.Clamp(fillW, thumbR, Math.Max(thumbR, w - thumbR));
            dc.DrawEllipse(Brushes.White, null, new Point(thumbX, h / 2.0), thumbR, thumbR);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsEnabled) return;

        _isDragging = true;
        CaptureMouse();
        UpdateFromPoint(e.GetPosition(this), commit: false);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_isDragging)
        {
            UpdateFromPoint(e.GetPosition(this), commit: false);
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_isDragging)
        {
            _isDragging = false;
            ReleaseMouseCapture();
            UpdateFromPoint(e.GetPosition(this), commit: true);
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnMouseEnter(MouseEventArgs e)
    {
        base.OnMouseEnter(e);
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        InvalidateVisual();
    }

    private void UpdateFromPoint(Point pt, bool commit)
    {
        if (ActualWidth <= 0) return;
        double ratio = Math.Clamp(pt.X / ActualWidth, 0.0, 1.0);
        Progress = ratio;
        if (commit)
        {
            SeekRequested?.Invoke(this, ratio);
        }
    }
}
