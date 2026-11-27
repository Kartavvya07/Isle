using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using MusicIsland.Models;
using MusicIsland.Services;
using MusicIsland.ViewModels;
using static MusicIsland.Services.NativeMethods;

namespace MusicIsland.Views;

public partial class IslandWindow : Window
{
    private const double CompactWidth = 220;
    private const double CompactHeight = 36;
    private const double CompactRadius = 18;

    private const double ExpandedWidth = 420;
    private const double ExpandedHeight = 184;
    private const double ExpandedLyricsHeight = 208;
    private const double ExpandedRadius = 28;

    private readonly IslandViewModel _viewModel;
    private readonly SettingsService _settingsService;
    private readonly Action _openSettings;
    private readonly Action _quitApp;
    private readonly DispatcherTimer _topmostTimer;

    private IntPtr _hwnd;
    private IslandState _visualState = IslandState.Hidden;

    public IslandWindow(
        IslandViewModel viewModel,
        SettingsService settingsService,
        Action openSettings,
        Action quitApp)
    {
        InitializeComponent();

        _viewModel = viewModel;
        _settingsService = settingsService;
        _openSettings = openSettings;
        _quitApp = quitApp;

        DataContext = _viewModel;
        _viewModel.PropertyChanged += OnViewModelPropertyChanged;
        _viewModel.TrackContentChanged += OnTrackContentChanged;
        _settingsService.SettingsChanged += OnSettingsChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        _topmostTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher)
        {
            Interval = TimeSpan.FromSeconds(2)
        };
        _topmostTimer.Tick += (_, _) => ReassertTopmost();

        // Keep window hidden initially until media starts playing
        Visibility = Visibility.Hidden;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        // WS_EX_TOOLWINDOW hides from Alt-Tab; WS_EX_NOACTIVATE prevents stealing focus on click
        var exStyle = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        exStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr(exStyle));

        UpdatePosition();
    }

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        UpdatePosition();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(UpdatePosition);
    }

    private void OnSettingsChanged(object? sender, AppSettings e)
    {
        Dispatcher.BeginInvoke(UpdatePosition);
    }

    private void UpdatePosition()
    {
        var s = _settingsService.Current;
        var monitor = MonitorService.GetTargetMonitor(s.MonitorMode, s.MonitorIndex);

        // Window width is max expanded width + horizontal shadow margins (24*2)
        double windowWidth = ExpandedWidth + 48;
        Left = monitor.LeftDip + (monitor.WidthDip - windowWidth) / 2.0;
        Top = monitor.TopDip + s.TopMargin - 8.0; // -8 accounts for top shadow margin
    }

    private void ReassertTopmost()
    {
        if (_hwnd == IntPtr.Zero || _visualState == IslandState.Hidden) return;
        SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IslandViewModel.State))
        {
            ApplyVisualState(_viewModel.State);
        }
        else if (e.PropertyName == nameof(IslandViewModel.ShowLyrics) && _visualState == IslandState.Expanded)
        {
            AnimateSize(ExpandedWidth, GetExpandedHeight(), ExpandedRadius, expand: true);
        }
    }

    private double GetExpandedHeight() =>
        _viewModel.ShowLyrics && _viewModel.HasLyrics ? ExpandedLyricsHeight : ExpandedHeight;

    private void ApplyVisualState(IslandState target)
    {
        var previous = _visualState;
        _visualState = target;

        if (target == IslandState.Hidden)
        {
            _topmostTimer.Stop();
            AnimateHide();
            return;
        }

        UpdatePosition();
        if (Visibility != Visibility.Visible)
        {
            Visibility = Visibility.Visible;
        }
        ReassertTopmost();
        AppLogger.Info($"IslandWindow -> {target} at ({Left:0},{Top:0}) Visible={IsVisible}");
        if (!_topmostTimer.IsEnabled) _topmostTimer.Start();

        if (previous == IslandState.Hidden)
        {
            AnimateShow();
        }

        if (target == IslandState.Compact)
        {
            ExpandedView.Visibility = Visibility.Collapsed;
            ExpandedView.Opacity = 0;
            CompactView.Visibility = Visibility.Visible;
            CrossFade(CompactView, 1.0, 150);
            AnimateSize(CompactWidth, CompactHeight, CompactRadius, expand: false);
        }
        else if (target == IslandState.Expanded)
        {
            CompactView.Visibility = Visibility.Collapsed;
            CompactView.Opacity = 0;
            ExpandedView.Visibility = Visibility.Visible;
            CrossFade(ExpandedView, 1.0, 180);
            AnimateSize(ExpandedWidth, GetExpandedHeight(), ExpandedRadius, expand: true);
        }
    }

    private void AnimateShow()
    {
        var slide = new DoubleAnimation(-24, 0, TimeSpan.FromMilliseconds(300))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 }
        };
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220));

        PillSlideTransform.BeginAnimation(TranslateTransform.YProperty, slide);
        PillBorder.BeginAnimation(OpacityProperty, fade);
    }

    private void AnimateHide()
    {
        var slide = new DoubleAnimation(-24, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
        };
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200));
        fade.Completed += (_, _) =>
        {
            if (_visualState == IslandState.Hidden)
            {
                Visibility = Visibility.Hidden;
            }
        };

        PillSlideTransform.BeginAnimation(TranslateTransform.YProperty, slide);
        PillBorder.BeginAnimation(OpacityProperty, fade);
    }

    private void AnimateSize(double width, double height, double radius, bool expand)
    {
        var duration = TimeSpan.FromMilliseconds(expand ? 350 : 250);
        IEasingFunction ease = expand
            ? new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.22 }
            : new CubicEase { EasingMode = EasingMode.EaseOut };

        PillBorder.BeginAnimation(WidthProperty, new DoubleAnimation(width, duration) { EasingFunction = ease });
        PillBorder.BeginAnimation(HeightProperty, new DoubleAnimation(height, duration) { EasingFunction = ease });

        var radiusAnim = new CornerRadiusAnimation(new CornerRadius(radius), duration) { EasingFunction = ease };
        PillBorder.BeginAnimation(Border.CornerRadiusProperty, radiusAnim);
    }

    private static void CrossFade(UIElement element, double toOpacity, int ms)
    {
        element.BeginAnimation(OpacityProperty, new DoubleAnimation(0, toOpacity, TimeSpan.FromMilliseconds(ms)));
    }

    private void OnTrackContentChanged(object? sender, EventArgs e)
    {
        if (_visualState == IslandState.Hidden) return;

        var activeView = _visualState == IslandState.Expanded ? (UIElement)ExpandedView : CompactView;
        CrossFade(activeView, 1.0, 160);

        // Subtle album art scale-in
        var scaleEase = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 };
        var scaleAnim = new DoubleAnimation(0.86, 1.0, TimeSpan.FromMilliseconds(220)) { EasingFunction = scaleEase };
        ArtScaleTransform.BeginAnimation(ScaleTransform.ScaleXProperty, scaleAnim);
        ArtScaleTransform.BeginAnimation(ScaleTransform.ScaleYProperty, scaleAnim);
    }

    private void OnWindowMouseEnter(object sender, MouseEventArgs e) => _viewModel.OnMouseEnter();
    private void OnWindowMouseLeave(object sender, MouseEventArgs e) => _viewModel.OnMouseLeave();

    private void OnWindowMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Middle)
        {
            _viewModel.CollapseImmediately();
            e.Handled = true;
        }
    }

    private void OnWindowKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _viewModel.CollapseImmediately();
            e.Handled = true;
        }
    }

    private void OnSeekRequested(object? sender, double ratio)
    {
        _ = _viewModel.SeekToRatioAsync(ratio);
    }

    private void OnSettingsMenuClick(object sender, RoutedEventArgs e) => _openSettings();
    private void OnHideOneHourMenuClick(object sender, RoutedEventArgs e) => _viewModel.HideForOneHour();
    private void OnQuitMenuClick(object sender, RoutedEventArgs e) => _quitApp();

    protected override void OnClosed(EventArgs e)
    {
        _topmostTimer.Stop();
        _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
        _viewModel.TrackContentChanged -= OnTrackContentChanged;
        _settingsService.SettingsChanged -= OnSettingsChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        base.OnClosed(e);
    }
}

/// <summary>
/// Animates Border.CornerRadius smoothly in WPF.
/// </summary>
internal sealed class CornerRadiusAnimation : AnimationTimeline
{
    public static readonly DependencyProperty ToProperty = DependencyProperty.Register(
        nameof(To), typeof(CornerRadius), typeof(CornerRadiusAnimation));

    public static readonly DependencyProperty EasingFunctionProperty = DependencyProperty.Register(
        nameof(EasingFunction), typeof(IEasingFunction), typeof(CornerRadiusAnimation));

    private CornerRadius? _from;

    public CornerRadius To
    {
        get => (CornerRadius)GetValue(ToProperty);
        set => SetValue(ToProperty, value);
    }

    public IEasingFunction? EasingFunction
    {
        get => (IEasingFunction?)GetValue(EasingFunctionProperty);
        set => SetValue(EasingFunctionProperty, value);
    }

    public CornerRadiusAnimation() { }

    public CornerRadiusAnimation(CornerRadius to, Duration duration)
    {
        To = to;
        Duration = duration;
    }

    public override Type TargetPropertyType => typeof(CornerRadius);

    protected override Freezable CreateInstanceCore() => new CornerRadiusAnimation();

    public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue, AnimationClock animationClock)
    {
        _from ??= defaultOriginValue is CornerRadius cr ? cr : new CornerRadius(0);
        double progress = animationClock.CurrentProgress ?? 0.0;
        if (EasingFunction is not null)
        {
            progress = EasingFunction.Ease(progress);
        }

        double tl = _from.Value.TopLeft + (To.TopLeft - _from.Value.TopLeft) * progress;
        double tr = _from.Value.TopRight + (To.TopRight - _from.Value.TopRight) * progress;
        double br = _from.Value.BottomRight + (To.BottomRight - _from.Value.BottomRight) * progress;
        double bl = _from.Value.BottomLeft + (To.BottomLeft - _from.Value.BottomLeft) * progress;
        return new CornerRadius(tl, tr, br, bl);
    }
}
