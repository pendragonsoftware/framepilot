using FramePilot.Player.Internal;

namespace FramePilot.Player;

public class Player : ContentView
{
    public static readonly BindableProperty FrameRateHintProperty =
        BindableProperty.Create(nameof(FrameRateHint), typeof(double?), typeof(Player), null);
    public static readonly BindableProperty FilePathProperty =
        BindableProperty.Create(nameof(FilePath), typeof(string), typeof(Player), default(string));
    public static readonly BindableProperty VolumeProperty =
        BindableProperty.Create(nameof(Volume), typeof(double), typeof(Player), 1.0);
    public static readonly BindableProperty PlaybackRateProperty =
        BindableProperty.Create(nameof(PlaybackRate), typeof(double), typeof(Player), 1.0);

    public string? FilePath
    {
        get => (string?)GetValue(FilePathProperty);
        set => SetValue(FilePathProperty, value);
    }

    public double Volume
    {
        get => (double)GetValue(VolumeProperty);
        set => SetValue(VolumeProperty, value);
    }

    public double PlaybackRate
    {
        get => (double)GetValue(PlaybackRateProperty);
        set => SetValue(PlaybackRateProperty, value);
    }

    public double? FrameRateHint
    {
        get => (double?)GetValue(FrameRateHintProperty);
        set => SetValue(FrameRateHintProperty, value);
    }

    // Simple helpers for frame<->time conversion
    internal TimeSpan FrameToTime(long frame) =>
        FrameRateHint is > 0 ? TimeSpan.FromSeconds(frame / FrameRateHint.Value) : TimeSpan.Zero;

    internal long TimeToFrame(TimeSpan ts) =>
        FrameRateHint is > 0 ? (long)Math.Round(ts.TotalSeconds * FrameRateHint.Value) : 0;

    // Events
    public event EventHandler<bool>? PlayingChanged;
    public event EventHandler<TimeSpan>? PositionChanged;

    internal void RaisePlayingChanged(bool playing) => PlayingChanged?.Invoke(this, playing);
    internal void RaisePositionChanged(TimeSpan t) => PositionChanged?.Invoke(this, t);

    public long GetCurrentFrame() => TimeToFrame(GetCurrentPosition());

    public void SeekToFrame(long frameIndex)
    {
        SeekTo(FrameToTime(frameIndex));
    }
    public void Play()
    {
        Handler?.Invoke(nameof(Play));
    }

    public void Pause()
    {
        Handler?.Invoke(nameof(Pause));
    }

    public void TogglePlayPause()
    {
        Handler?.Invoke(nameof(TogglePlayPause));
    }

    public void SeekTo(TimeSpan position)
    {
        Handler?.Invoke(nameof(SeekTo), position);
    }

    public TimeSpan GetCurrentPosition()
    {
        return (Handler as IFramePilotHandler)?.PlatformGetCurrent() ?? TimeSpan.Zero;
    }
}