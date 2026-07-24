using System.Windows.Input;
using FramePilot.Engine;
using FramePilot.Player.Slider;
using Microsoft.Maui.Controls.Shapes;

namespace FramePilot.Player;

public class Controls : ContentView
{
    public static readonly BindableProperty EngineProperty =
       BindableProperty.Create(nameof(Engine), typeof(IVideoEngineManager), typeof(Controls),
           propertyChanged: AttachToEngine);

    public static readonly BindableProperty ViewerProperty =
        BindableProperty.Create(nameof(Viewer), typeof(Viewer), typeof(Controls));

    public static readonly BindableProperty FrameChangedCommandProperty =
        BindableProperty.Create(nameof(FrameChangedCommand), typeof(ICommand), typeof(Controls));

    public static readonly BindableProperty FrameIndexMarkersProperty =
        BindableProperty.Create(nameof(FrameIndexMarkers), typeof(int[]), typeof(Controls),
            propertyChanged: FrameIndexMarkersChanged);

    public IVideoEngineManager? Engine
    {
        get => (IVideoEngineManager?)GetValue(EngineProperty);
        set => SetValue(EngineProperty, value);
    }

    public Viewer? Viewer
    {
        get => (Viewer?)GetValue(ViewerProperty);
        set { SetValue(ViewerProperty, value); }
    }

    public ICommand FrameChangedCommand
    {
        get => (ICommand)GetValue(FrameChangedCommandProperty);
        set => SetValue(FrameChangedCommandProperty, value);
    }

    public int[] FrameIndexMarkers
    {
        get => (int[])GetValue(FrameIndexMarkersProperty);
        set => SetValue(FrameIndexMarkersProperty, value);
    }

    private readonly SnapSlider _slider;
    private readonly Label _frameLabel;
    private readonly TransportButton _buttonPrevious;
    private readonly TransportButton _buttonReversePlay;
    private readonly TransportButton _buttonPlayPause;
    private readonly TransportButton _buttonNext;
    private readonly Label _timeLabel;

    private bool _isPlaying = false;
    private bool _firstFrameDefaulted = false;
    private bool _updatingFromPlayback = false;

    public Controls()
    {
        (Content, _slider, _frameLabel, _buttonPrevious, _buttonReversePlay, _buttonPlayPause, _buttonNext, _timeLabel)
            = BuildMainGrid();
    }

    private static void AttachToEngine(BindableObject b, object o, object n)
    {
        var control = (Controls)b;

        if (o is IVideoEngineManager oldEng)
        {
            oldEng.OnFrameCached -= control.OnFrameCached;
            oldEng.OnFramesUncached -= control.OnFramesUncached;
            oldEng.OnVideoOpened -= control.OnVideoOpened;
            oldEng.OnPlaybackFrameAdvanced -= control.OnPlaybackFrameAdvanced;
            oldEng.OnPlaybackStopped -= control.OnPlaybackStopped;
        }

        if (n is IVideoEngineManager eng)
        {
            control.Engine = eng;

            if (eng.IsOpen) control.InitializeForVideo();

            eng.OnFrameCached += control.OnFrameCached;
            eng.OnFramesUncached += control.OnFramesUncached;
            eng.OnVideoOpened += control.OnVideoOpened;
            eng.OnPlaybackFrameAdvanced += control.OnPlaybackFrameAdvanced;
            eng.OnPlaybackStopped += control.OnPlaybackStopped;
        }
    }

    private static void FrameIndexMarkersChanged(BindableObject b, object o, object n)
    {
        var control = (Controls)b;
        control.EnsureTicks();
    }

    private void InitializeForVideo()
    {
        _slider.IsEnabled = true;
        _slider.Minimum = 0;
        _slider.Maximum = Engine!.VideoInfo!.FrameCount - 1;
        _slider.SnapInterval = SnapInterval.FromValues([]);

        _buttonPrevious.IsEnabled = _buttonNext.IsEnabled = true;
        _buttonReversePlay.IsEnabled = _buttonPlayPause.IsEnabled = true;

        EnsureTicks();

        UpdateGuiLabels(0);
    }

    private void EnsureTicks()
    {
        if (FrameIndexMarkers != null)
        {
            _slider.Ticks = FrameIndexMarkers.Select(x => new SliderTick
            {
                Text = x.ToString(),
                Value = x
            }).ToList();
        }
    }

    private void OnVideoOpened(object? sender, VideoInformation _)
    {
        Application.Current?.Dispatcher.Dispatch(() =>
        {
            InitializeForVideo();
        });
    }

    private static string BuildTimecode(double currentS, double durationS)
    {
        static string tc(double s)
        {
            var t = TimeSpan.FromSeconds(s);
            int h = (int)t.TotalHours;
            return $"{h:00}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds / 10:00}";
        }
        return $"{tc(currentS)} / {tc(Math.Max(0, durationS))}";
    }

    private void OnReversePlayClicked(object? sender, EventArgs e)
    {
        StartPlay(reverse: true);
    }

    private void OnPlayPauseClicked(object? sender, EventArgs e)
    {
        if (!_isPlaying)
        {
            StartPlay(reverse: false);
        }
        else
        {
            StopPlay();
        }
    }

    private void StartPlay(bool reverse)
    {
        if (Engine is null || !Engine.IsOpen || Viewer is null) return;

        _buttonPlayPause.Icon = TransportIcon.Pause;
        _buttonReversePlay.IsEnabled = false;

        var frameIndex = _slider.Value;
        Engine.PopulateCache(frameIndex);
        if (reverse)
        {
            Viewer.ReversePlay();
        }
        else
        {
            Viewer.Play();
        }

        _isPlaying = true;
    }

    private void StopPlay()
    {
        if (Engine is null || !Engine.IsOpen || Viewer is null) return;

        Viewer.Pause();
        _buttonPlayPause.Icon = TransportIcon.Play;
        _buttonReversePlay.IsEnabled = true;

        _isPlaying = false;
    }

    private void OnPrevClicked(object? sender, EventArgs e)
    {
        if (Engine is null || !Engine.IsOpen) return;

        if (_isPlaying)
        {
            StopPlay();
        }

        if (_slider.Value > 0)
        {
            _slider.DecrementValue();
            if (FrameChangedCommand?.CanExecute(_slider.Value) == true)
            {
                FrameChangedCommand?.Execute(_slider.Value);
            }
        }
    }

    private void OnNextClicked(object? sender, EventArgs e)
    {
        if (Engine is null || !Engine.IsOpen) return;

        if (_isPlaying)
        {
            StopPlay();
        }

        if (_slider.Value < Engine!.VideoInfo!.FrameCount - 1)
        {
            _slider.IncrementValue();
            if (FrameChangedCommand?.CanExecute(_slider.Value) == true)
            {
                FrameChangedCommand?.Execute(_slider.Value);
            }
        }
    }

    private void slider_ValueChanged(object? sender, SnapValueChangedEventArgs e)
    {
        if (Engine is null || !Engine.IsOpen) return;

        var frameIndex = (int)e.NewValue;
        if (_updatingFromPlayback)
        {
            UpdateGuiLabels(frameIndex);
            return;
        }

        Engine.PopulateCache(frameIndex);
        if (Viewer != null)
        {
            Application.Current!.Dispatcher.Dispatch(() =>
            {
                Viewer.SetFrameIndex(frameIndex);
            });
        }

        if (FrameChangedCommand?.CanExecute(frameIndex) == true)
        {
            FrameChangedCommand?.Execute(frameIndex);
        }

        Application.Current!.Dispatcher.Dispatch(() =>
        {
            UpdateGuiLabels(frameIndex);
        });
    }

    private void OnPlaybackFrameAdvanced(object? sender, int frameIndex)
    {
        Application.Current?.Dispatcher.Dispatch(() =>
        {
            _updatingFromPlayback = true;
            try
            {
                _slider.Value = frameIndex;
                UpdateGuiLabels(frameIndex);
            }
            finally
            {
                _updatingFromPlayback = false;
            }
        });
    }

    private void OnPlaybackStopped(object? sender, EventArgs e)
    {
        Application.Current?.Dispatcher.Dispatch(() =>
        {
            _isPlaying = false;
            _buttonPlayPause.Icon = TransportIcon.Play;
            _buttonReversePlay.IsEnabled = true;
        });
    }

    private void OnFrameCached(object? sender, int frameIndex)
    {
        if (Engine is null || !Engine.IsOpen) return;

        Application.Current?.Dispatcher.Dispatch(() =>
        {
            _slider.AddSnapInterval(frameIndex);
        });

        if (!_firstFrameDefaulted && Viewer != null)
        {
            Application.Current!.Dispatcher.Dispatch(() =>
            {
                Viewer.SetFrameIndex(frameIndex);
            });
            _firstFrameDefaulted = true;
        }
    }

    private void OnFramesUncached(object? sender, int[] indices)
    {
        Application.Current!.Dispatcher.Dispatch(() =>
        {
            _slider.RemoveSnapIntervals(indices);
        });
    }

    private void UpdateGuiLabels(int currentFrameIndex)
    {
        if (Engine is null || !Engine.IsOpen)
        {
            _frameLabel.Text = "";
            _timeLabel.Text = "";
            return;
        }

        _frameLabel.Text = $"Frame: {currentFrameIndex + 1:n0} / {Engine!.VideoInfo!.FrameCount:n0}";
        var timeS = Engine.GetTimestampSeconds(currentFrameIndex);
        var durationS = Engine.GetTimestampSeconds(Engine!.VideoInfo!.FrameCount - 1);
        _timeLabel.Text = BuildTimecode(timeS, durationS);
    }

    private (Grid, SnapSlider, Label, TransportButton, TransportButton, TransportButton, TransportButton, Label) BuildMainGrid()
    {
        var slider = new SnapSlider
        {
            Minimum = 0,
            Maximum = 1,
            Value = 0,
            IsEnabled = false,
        };
        slider.ValueChanged += slider_ValueChanged;

        var frameLabel = new Label
        {
            FontSize = 12,
            TextColor = Colors.White,
            VerticalOptions = LayoutOptions.Center
        };

        var buttonPrevious = new TransportButton(TransportIcon.PreviousFrame, "Previous frame");
        buttonPrevious.Clicked += OnPrevClicked;

        var buttonReversePlay = new TransportButton(TransportIcon.ReversePlay, "Reverse play");
        buttonReversePlay.Clicked += OnReversePlayClicked;

        var buttonPlayPause = new TransportButton(TransportIcon.Play, "Play or pause");
        buttonPlayPause.Clicked += OnPlayPauseClicked;

        var buttonNext = new TransportButton(TransportIcon.NextFrame, "Next frame");
        buttonNext.Clicked += OnNextClicked;

        var timeLabel = new Label
        {
            FontSize = 12,
            TextColor = Colors.White,
            HorizontalOptions = LayoutOptions.End,
            VerticalOptions = LayoutOptions.Center
        };

        var mainGrid = new Grid()
        {
            Padding = 12,
            BackgroundColor = Color.FromArgb("#D90F1B2B"),
            HorizontalOptions = LayoutOptions.Fill,
            RowDefinitions = [
                new RowDefinition(GridLength.Auto),
                new RowDefinition(GridLength.Auto)],
        };

        var subGrid = new Grid
        {
            ColumnDefinitions = [
                new ColumnDefinition(GridLength.Star),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Auto),
                new ColumnDefinition(GridLength.Star)],
            ColumnSpacing = 12
        };

        subGrid.Add(frameLabel);
        subGrid.Add(buttonPrevious, 1);
        subGrid.Add(buttonReversePlay, 2);
        subGrid.Add(buttonPlayPause, 3);
        subGrid.Add(buttonNext, 4);
        subGrid.Add(timeLabel, 5);

        mainGrid.Add(slider);
        mainGrid.Add(subGrid, 0, 1);

        return (mainGrid, slider, frameLabel, buttonPrevious, buttonReversePlay, buttonPlayPause, buttonNext, timeLabel);
    }

    private enum TransportIcon
    {
        PreviousFrame,
        ReversePlay,
        Play,
        Pause,
        NextFrame
    }

    private sealed class TransportButton : Border
    {
        private static readonly Color SurfaceColor = Color.FromArgb("#F7FAFF");
        private static readonly Color IconColor = Color.FromArgb("#0F1B2B");
        private static readonly Color StrokeColor = Color.FromArgb("#0D6CF2");
        private readonly Microsoft.Maui.Controls.Shapes.Path _iconPath;
        private TransportIcon _icon;

        public event EventHandler? Clicked;

        public TransportButton(TransportIcon icon, string description)
        {
            WidthRequest = 52;
            HeightRequest = 52;
            Padding = 13;
            BackgroundColor = SurfaceColor;
            Stroke = new SolidColorBrush(StrokeColor);
            StrokeThickness = 1;
            StrokeShape = new RoundRectangle { CornerRadius = 26 };
            HorizontalOptions = LayoutOptions.Center;
            VerticalOptions = LayoutOptions.Center;
            SemanticProperties.SetDescription(this, description);

            _iconPath = new Microsoft.Maui.Controls.Shapes.Path
            {
                Aspect = Stretch.Uniform,
                Fill = new SolidColorBrush(IconColor),
                HorizontalOptions = LayoutOptions.Center,
                VerticalOptions = LayoutOptions.Center,
                HeightRequest = 24,
                WidthRequest = 24
            };
            Content = _iconPath;
            Icon = icon;

            GestureRecognizers.Add(new TapGestureRecognizer
            {
                Command = new Command(() =>
                {
                    if (IsEnabled)
                    {
                        Clicked?.Invoke(this, EventArgs.Empty);
                    }
                })
            });
        }

        public TransportIcon Icon
        {
            get => _icon;
            set
            {
                _icon = value;
                _iconPath.Data = CreateGeometry(value);
            }
        }

        protected override void OnPropertyChanged(string? propertyName = null)
        {
            base.OnPropertyChanged(propertyName);

            if (propertyName == IsEnabledProperty.PropertyName)
            {
                Opacity = IsEnabled ? 1 : 0.38;
            }
        }

        private static Geometry CreateGeometry(TransportIcon icon)
        {
            return icon switch
            {
                TransportIcon.PreviousFrame => CreateGeometry(
                    [new Point(5, 4), new Point(8, 4), new Point(8, 20), new Point(5, 20)],
                    [new Point(19, 5), new Point(9, 12), new Point(19, 19)]),
                TransportIcon.ReversePlay => CreateGeometry(
                    [new Point(18, 4), new Point(6, 12), new Point(18, 20)]),
                TransportIcon.Play => CreateGeometry(
                    [new Point(7, 4), new Point(20, 12), new Point(7, 20)]),
                TransportIcon.Pause => CreateGeometry(
                    [new Point(6, 4), new Point(10, 4), new Point(10, 20), new Point(6, 20)],
                    [new Point(14, 4), new Point(18, 4), new Point(18, 20), new Point(14, 20)]),
                TransportIcon.NextFrame => CreateGeometry(
                    [new Point(16, 4), new Point(19, 4), new Point(19, 20), new Point(16, 20)],
                    [new Point(5, 5), new Point(15, 12), new Point(5, 19)]),
                _ => CreateGeometry([new Point(7, 4), new Point(20, 12), new Point(7, 20)])
            };
        }

        private static PathGeometry CreateGeometry(params Point[][] figures)
        {
            var geometry = new PathGeometry();

            foreach (var points in figures)
            {
                if (points.Length == 0)
                {
                    continue;
                }

                var figure = new PathFigure
                {
                    StartPoint = points[0],
                    IsClosed = true,
                    IsFilled = true
                };

                for (var i = 1; i < points.Length; i++)
                {
                    figure.Segments.Add(new LineSegment { Point = points[i] });
                }

                geometry.Figures.Add(figure);
            }

            return geometry;
        }
    }
}
