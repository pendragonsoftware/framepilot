namespace FramePilot.Engine;

/// <summary>
/// Plays PCM audio produced by <see cref="IVideoEngineManager.OnAudioReady"/>. Platform-specific
/// (mirrors <see cref="IFrameRenderer"/>): implementations own a native audio device/session and
/// are constructed/disposed by the platform's <c>ViewerHandler</c>.
/// </summary>
public interface IAudioOutput : IDisposable
{
    void Submit(AudioChunk chunk);

    /// <summary>Drops any buffered-but-not-yet-played audio (e.g. on a scrub jump or seek).</summary>
    void Reset();
}
