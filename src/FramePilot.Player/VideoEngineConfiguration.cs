using FramePilot.Engine;

namespace FramePilot.Player;

public class VideoEngineConfiguration
{
    /// <summary>
    /// The way the planes of images are stored. BGRA is full size, YUV420P and NV12 
    /// can perform better with GPU and take up less space.
    /// Defaults to YUV420P.
    /// </summary>
    public PixelFormat PixelFormat { get; set; } = PixelFormat.YUV420P;

    /// <summary>
    /// Target memory budget, in megabytes, for frames cached in system RAM around the current
    /// position. Only used when <see cref="UseGpu"/> is false. Converted internally to an
    /// equivalent frame/keyframe window using the opened video's resolution and pixel format,
    /// and can be changed at any time (including mid-playback) via
    /// <see cref="IVideoEngineManager.SetRamCacheBudgetMb"/> - the cache will grow or shrink to fit.
    /// Defaults to 256 MB.
    /// </summary>
    public int RamCacheBudgetMb { get; set; } = 256;

    /// <summary>
    /// Target memory budget, in megabytes, for frames cached in VRAM (GPU textures) around the
    /// current position. Only used when <see cref="UseGpu"/> is true. Converted internally the
    /// same way as <see cref="RamCacheBudgetMb"/>, and can be changed at any time via
    /// <see cref="IVideoEngineManager.SetGpuCacheBudgetMb"/>.
    /// Defaults to 512 MB.
    /// </summary>
    public int GpuCacheBudgetMb { get; set; } = 512;

    /// <summary>
    /// Opens and decodes audio through a separate engine when true. Set to false for silent
    /// preview/scrub scenarios to avoid the extra FFmpeg audio engine and decoder state.
    /// Defaults to true.
    /// </summary>
    public bool EnableAudio { get; set; } = true;

    /// <summary>
    /// Enables the surrounding frame/keyframe cache. Set to false for scrubber-style scenarios
    /// that should only decode the latest requested frame and cancel obsolete work.
    /// Defaults to true.
    /// </summary>
    public bool CachingEnabled { get; set; } = true;

    /// <summary>
    /// Will use the GPU and VRAM to cache frames if true (recommended).
    /// Defaults to true.
    /// This is a startup-only setting; switching between GPU and RAM storage mid-session is not supported.
    /// </summary>
    public bool UseGpu { get; set; } = true;
}
