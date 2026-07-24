using FramePilot.Engine;

namespace FramePilot.Player;

public class Viewer : View
{
    public static readonly BindableProperty EngineProperty =
        BindableProperty.Create(nameof(Engine), typeof(IVideoEngineManager), typeof(Viewer));

    public static readonly BindableProperty PlaybackRateProperty =
        BindableProperty.Create(nameof(PlaybackRate), typeof(double), typeof(Viewer), 1.0);

    public IVideoEngineManager? Engine
    {
        get => (IVideoEngineManager?)GetValue(EngineProperty);
        set => SetValue(EngineProperty, value);
    }

    public double PlaybackRate
    {
        get => (double)GetValue(PlaybackRateProperty);
        set => SetValue(PlaybackRateProperty, value);
    }

    public void SetFrameIndex(int frameIndex)
    {
        if (Handler != null)
        {
            Handler.Invoke("SetFrameIndex", frameIndex);
        }
    }

    /// <summary>Enters play mode: continuously streams frame+audio from the current position.</summary>
    public void Play() => Handler?.Invoke(nameof(Play));

    /// <summary>Enters reverse play mode: continuously streams frame+audio backward from the current position.</summary>
    public void ReversePlay() => Handler?.Invoke(nameof(ReversePlay));

    /// <summary>Stops play mode started by <see cref="Play"/>.</summary>
    public void Pause() => Handler?.Invoke(nameof(Pause));
}
