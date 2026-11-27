using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace MusicIsland.Views.Controls;

public sealed class MarqueeTextBlock : ContentControl
{
    private readonly TextBlock _textBlock;
    private readonly TranslateTransform _transform;
    private Storyboard? _storyboard;

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(MarqueeTextBlock),
        new PropertyMetadata(string.Empty, OnTextChanged));

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public MarqueeTextBlock()
    {
        ClipToBounds = true;
        _transform = new TranslateTransform();
        _textBlock = new TextBlock
        {
            RenderTransform = _transform,
            TextTrimming = TextTrimming.None,
            TextWrapping = TextWrapping.NoWrap,
            VerticalAlignment = VerticalAlignment.Center
        };

        Content = _textBlock;
        SizeChanged += (_, _) => UpdateMarquee();
        Loaded += (_, _) => UpdateMarquee();
        Unloaded += (_, _) => StopMarquee();
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var control = (MarqueeTextBlock)d;
        control._textBlock.Text = e.NewValue as string ?? string.Empty;
        control.UpdateMarquee();
    }

    private void StopMarquee()
    {
        _storyboard?.Stop(this);
        _storyboard = null;
        _transform.BeginAnimation(TranslateTransform.XProperty, null);
        _transform.X = 0;
    }

    private void UpdateMarquee()
    {
        StopMarquee();

        if (!IsLoaded || ActualWidth <= 0 || string.IsNullOrEmpty(_textBlock.Text))
            return;

        _textBlock.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double textWidth = _textBlock.DesiredSize.Width;
        double containerWidth = ActualWidth;

        if (textWidth <= containerWidth + 2)
            return;

        double overflow = textWidth - containerWidth + 10;
        double scrollSeconds = Math.Max(2.5, overflow / 28.0);
        const double pauseSeconds = 1.6;

        var anim = new DoubleAnimationUsingKeyFrames
        {
            RepeatBehavior = RepeatBehavior.Forever
        };

        var t1 = TimeSpan.FromSeconds(pauseSeconds);
        var t2 = t1 + TimeSpan.FromSeconds(scrollSeconds);
        var t3 = t2 + TimeSpan.FromSeconds(pauseSeconds);
        var t4 = t3 + TimeSpan.FromSeconds(scrollSeconds);

        anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(t1)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, KeyTime.FromTimeSpan(t2)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, KeyTime.FromTimeSpan(t3)));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(t4)));

        _storyboard = new Storyboard();
        _storyboard.Children.Add(anim);
        Storyboard.SetTarget(anim, _textBlock);
        Storyboard.SetTargetProperty(anim, new PropertyPath("(UIElement.RenderTransform).(TranslateTransform.X)"));
        _storyboard.Begin(this, isControllable: true);
    }
}
