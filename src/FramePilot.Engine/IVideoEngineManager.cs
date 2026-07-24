using System.Threading;

namespace FramePilot.Engine;

public interface IVideoEngineManager : IDisposable
{
    event EventHandler<int>? OnFrameCached;
    event EventHandler<int[]>? OnFramesUncached;
    event EventHandler<VideoInformation>? OnVideoOpened;
    event EventHandler? OnCacheBudgetApplied;

    /// <summary>
    /// Raised with the audio belonging to a single video frame, requested implicitly whenever
    /// the current frame changes (see <see cref="RenderFrame"/>/<see cref="PopulateCache"/>) -
    /// the "sound for this frame" a consumer should play on a single-step forward/backward.
    /// Never raised for sources with no audio track (<see cref="HasAudio"/> is false).
    /// </summary>
    event EventHandler<(int FrameIndex, AudioChunk Audio)>? OnAudioReady;

    /// <summary>
    /// Raised once per frame while in play mode (see <see cref="EnterPlayMode"/>), for the
    /// consumer to render via <see cref="RenderFrame"/> - the manager has no renderer of its
    /// own, so it can't push pixels directly the way it pushes <see cref="OnAudioReady"/> to an
    /// audio output. Not raised for a frame that hasn't finished decoding yet by the time its
    /// tick arrives; playback stays paced to the video clock rather than blocking on decode.
    /// </summary>
    event EventHandler<int>? OnPlaybackFrameAdvanced;

    /// <summary>Raised when play mode stops, either explicitly or because playback reached the end.</summary>
    event EventHandler? OnPlaybackStopped;

    VideoInformation? VideoInfo { get; }
    bool IsOpen { get; }

    /// <summary>
    /// True if audio decode is enabled for this manager and the currently open video has an audio track.
    /// Use <see cref="VideoInfo"/>.<c>HasAudio</c> to inspect the source file independent of playback settings.
    /// </summary>
    bool HasAudio { get; }

    /// <summary>True while in play mode (see <see cref="EnterPlayMode"/>).</summary>
    bool IsPlaying { get; }

    /// <summary>Playback speed multiplier used for play-mode video pacing and audio time scaling.</summary>
    double PlaybackRate { get; set; }

    /// <summary>
    /// True if frames are being cached in GPU/VRAM, false if cached in system RAM.
    /// Fixed for the lifetime of this instance (set via startup configuration).
    /// </summary>
    bool IsGpuMode { get; }

    /// <summary>
    /// Controls whether the manager maintains a surrounding frame/keyframe cache. When false,
    /// seek requests cancel obsolete work and decode only the latest requested frame.
    /// </summary>
    bool CachingEnabled { get; set; }

    /// <summary>The most recently requested cache budget, in megabytes (see <see cref="SetCacheBudgetMb"/>).</summary>
    int RequestedCacheBudgetMb { get; }

    /// <summary>The most recently requested system RAM cache budget, in megabytes.</summary>
    int RequestedRamCacheBudgetMb { get; }

    /// <summary>The most recently requested GPU/VRAM cache budget, in megabytes.</summary>
    int RequestedGpuCacheBudgetMb { get; }

    /// <summary>
    /// An estimate, in megabytes, of memory actually used by the current cache given the video's
    /// resolution/format. Approximate: the MB-to-frame-window conversion is conservative, so actual
    /// usage is typically at or under <see cref="RequestedCacheBudgetMb"/>, except when a very tight
    /// budget or unusually large keyframe intervals force a minimum-sized window.
    /// </summary>
    int EffectiveCacheBudgetMb { get; }

    /// <summary>Number of frames currently held in the cache.</summary>
    int CachedFrameCount { get; }

    Task Open(string path, CancellationToken cancellationToken = default);
    void Close();

    bool IsFrameGpu(int frameIndex);
    void RenderFrame(int frameIndex, IFrameRenderer renderer);

    void PopulateCache(int frameIndex, CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts continuously streaming frame+audio from the current position, mimicking normal
    /// playback: a timer paced to the video's frame rate advances the playhead, keeps the cache
    /// read ahead of it, raises <see cref="OnPlaybackFrameAdvanced"/> per frame and
    /// <see cref="OnAudioReady"/> for its audio. No-op if already playing or nothing is open.
    /// </summary>
    void EnterPlayMode(CancellationToken cancellationToken = default);

    /// <summary>Starts play mode in reverse from the current frame toward the beginning.</summary>
    void EnterReversePlayMode(CancellationToken cancellationToken = default);

    /// <summary>Stops play mode started by <see cref="EnterPlayMode"/>. No-op if not playing.</summary>
    void ExitPlayMode();

    /// <summary>
    /// Sets the target cache memory budget, in megabytes, and immediately re-applies it: if a video
    /// is open, the cache is trimmed (or expanded on the next seek) to fit the new budget around the
    /// current position. Safe to call at any time, including mid-playback.
    /// </summary>
    void SetCacheBudgetMb(int megabytes);

    /// <summary>
    /// Sets the target system RAM cache budget, in megabytes. Applies immediately when the manager
    /// is in RAM mode; otherwise the requested value is retained for consumers/configuration UI.
    /// </summary>
    void SetRamCacheBudgetMb(int megabytes);

    /// <summary>
    /// Sets the target GPU/VRAM cache budget, in megabytes. Applies immediately when the manager
    /// is in GPU mode; otherwise the requested value is retained for consumers/configuration UI.
    /// </summary>
    void SetGpuCacheBudgetMb(int megabytes);
}
