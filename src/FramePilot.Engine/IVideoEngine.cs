namespace FramePilot.Engine;

public interface IVideoEngine : IDisposable
{
    event EventHandler<(int FrameIndex, ICachedFrame Frame)>? OnFrameReady;
    event EventHandler<(int FrameIndex, AudioChunk Audio)>? OnAudioReady;

    VideoInformation? VideoInfo { get; }
    int[] KeyFrameIndices { get; }

    Task Open(string path, CancellationToken cancellationToken = default);
    Task<VideoInformation> OpenAndRetrieveMetadata(string path, CancellationToken cancellationToken = default);
    void Close();

    void RequestFrameRange(int startFrame, int count, CancellationToken cancellationToken = default);
    void RequestKeyFrameSet(int[] indices, CancellationToken cancellationToken = default);
    void RequestFrameSet(int[] indices, CancellationToken cancellationToken = default);

    /// <summary>
    /// Decodes the audio belonging to video frames [startFrame, startFrame + count) and raises
    /// <see cref="OnAudioReady"/> once per frame index as each frame's audio window finishes
    /// decoding. No-op (no events raised) if the opened source has no audio track.
    /// </summary>
    void RequestAudioRange(int startFrame, int count, CancellationToken cancellationToken = default);

    void SetPlaybackRate(double playbackRate);
    void CancelPendingRequests();
}