using Microsoft.Maui.Controls.Shapes;

namespace FramePilot.Player;

public sealed class SubtitleOverlay : ContentView
{
    public static readonly BindableProperty SubtitlesProperty =
        BindableProperty.Create(nameof(Subtitles), typeof(Subtitles), typeof(SubtitleOverlay), propertyChanged: RefreshSubtitle);

    public static readonly BindableProperty FrameIndexProperty =
        BindableProperty.Create(nameof(FrameIndex), typeof(int), typeof(SubtitleOverlay), 0, propertyChanged: RefreshSubtitle);

    public static readonly BindableProperty PlaybackPositionProperty =
        BindableProperty.Create(nameof(PlaybackPosition), typeof(TimeSpan?), typeof(SubtitleOverlay), null, propertyChanged: RefreshSubtitle);

    private readonly Border _subtitleContainer;
    private readonly Label _subtitleLabel;

    public Subtitles? Subtitles
    {
        get => (Subtitles?)GetValue(SubtitlesProperty);
        set => SetValue(SubtitlesProperty, value);
    }

    public int FrameIndex
    {
        get => (int)GetValue(FrameIndexProperty);
        set => SetValue(FrameIndexProperty, value);
    }

    public TimeSpan? PlaybackPosition
    {
        get => (TimeSpan?)GetValue(PlaybackPositionProperty);
        set => SetValue(PlaybackPositionProperty, value);
    }

    public SubtitleOverlay()
    {
        _subtitleLabel = new Label
        {
            TextColor = Colors.White,
            FontSize = 18,
            HorizontalTextAlignment = TextAlignment.Center,
            VerticalTextAlignment = TextAlignment.Center,
            LineBreakMode = LineBreakMode.WordWrap,
            Margin = new Thickness(12, 8)
        };

        _subtitleContainer = new Border
        {
            StrokeThickness = 0,
            StrokeShape = new RoundRectangle { CornerRadius = 8 },
            BackgroundColor = Color.FromRgba(0, 0, 0, 180),
            HorizontalOptions = LayoutOptions.Center,
            VerticalOptions = LayoutOptions.End,
            MaximumWidthRequest = 800,
            IsVisible = false,
            Content = _subtitleLabel
        };

        Content = _subtitleContainer;
        InputTransparent = true;
    }

    private static void RefreshSubtitle(BindableObject bindable, object oldValue, object newValue)
    {
        ((SubtitleOverlay)bindable).RefreshSubtitle();
    }

    private void RefreshSubtitle()
    {
        var spans = Subtitles?.Spans;
        if (spans is null || spans.Count == 0)
        {
            _subtitleContainer.IsVisible = false;
            _subtitleLabel.Text = string.Empty;
            return;
        }

        var frameIndex = FrameIndex;
        var position = PlaybackPosition;

        var matchingSpan = spans.FirstOrDefault(span =>
            (frameIndex >= span.StartFrame && frameIndex <= span.EndFrame)
            || (position.HasValue && position.Value >= span.Start && position.Value <= span.End));

        if (matchingSpan is null)
        {
            _subtitleContainer.IsVisible = false;
            _subtitleLabel.Text = string.Empty;
            return;
        }

        _subtitleContainer.IsVisible = true;
        _subtitleLabel.Text = matchingSpan.Text;
    }
}
