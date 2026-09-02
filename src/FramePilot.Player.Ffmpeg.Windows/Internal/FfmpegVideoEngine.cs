using System.Buffers;
using System.Diagnostics;
using System.Runtime.InteropServices;

using FramePilot.Engine;

namespace FramePilot.Player.Ffmpeg.Internal;

internal sealed class FfmpegVideoEngine : IVideoEngine
{
    private readonly IFrameFactory _frameFactory;

    public event EventHandler<(int FrameIndex, ICachedFrame Frame)>? OnFrameReady;
    public event EventHandler<(int FrameIndex, AudioChunk Audio)>? OnAudioReady;

    private nint _handle = nint.Zero;
    private readonly NativeMethods.EngineFrameReadyCallback? _cbFrameReadyPinned; // keep delegate alive
    private readonly NativeMethods.EngineAudioReadyCallback? _cbAudioReadyPinned; // keep delegate alive
    private readonly NativeMethods.LogCallback? _cbLogPinned; // keep delegate alive
    private volatile bool _disposed;

    private PixelFormat _format;
    private readonly bool _useHardwareAcceleration;
    private readonly bool _useGpuForFrames;
    private readonly bool _enableAudio;
    private VideoInformation? _info;
    private Dictionary<int, long> _frameToPtsMappings = [];

    public VideoInformation? VideoInfo { get; private set; }
    public int[] KeyFrameIndices => _frameToPtsMappings.Select(x => x.Key).ToArray();

    public FfmpegVideoEngine(PixelFormat format, bool useHardwareAcceleration, bool useGpuForFrames, IFrameFactory frameFactory, bool enableAudio = true)
    {
        _frameFactory = frameFactory;

        _format = format;
        _useHardwareAcceleration = useHardwareAcceleration;
        _useGpuForFrames = useGpuForFrames;
        _enableAudio = enableAudio;

        _cbFrameReadyPinned = OnNativeFrameReady;
        _cbAudioReadyPinned = OnNativeAudioReady;
        _handle = NativeMethods.vfs_create(_cbFrameReadyPinned, _cbAudioReadyPinned);
        if (_handle == nint.Zero)
        {
            throw new InvalidOperationException(BuildNativeError("vfs_create"));
        }

        _cbLogPinned = OnLog;
        NativeMethods.vfs_set_log_callback(_cbLogPinned);
    }

    private static string BuildNativeError(string operation, int? nativeCode = null)
    {
        var detail = NativeMethods.GetLastError();
        if (string.IsNullOrWhiteSpace(detail))
        {
            return nativeCode.HasValue
                ? $"{operation} failed (native code {nativeCode.Value})."
                : $"{operation} failed.";
        }

        return nativeCode.HasValue
            ? $"{operation} failed (native code {nativeCode.Value}): {detail}"
            : $"{operation} failed: {detail}";
    }

    private static void ThrowIfNativeFailed(string operation, int nativeCode)
    {
        if (nativeCode == 0)
        {
            return;
        }

        throw new InvalidOperationException(BuildNativeError(operation, nativeCode));
    }

    private static void ThrowIfNativeErrorPresent(string operation)
    {
        var detail = NativeMethods.GetLastError();
        if (!string.IsNullOrWhiteSpace(detail))
        {
            throw new InvalidOperationException($"{operation} failed: {detail}");
        }
    }

    private static string BuildNativeInvocationExceptionMessage(string operation, Exception ex)
    {
        return $"{BuildNativeError(operation)} Native invocation threw {ex.GetType().Name}: {ex.Message}";
    }

    private static T InvokeNative<T>(string operation, Func<T> nativeCall)
    {
        NativeMethods.vfs_clear_last_error();
        try
        {
            return nativeCall();
        }
        catch (Exception ex) when (ex is ExternalException or SEHException)
        {
            throw new InvalidOperationException(BuildNativeInvocationExceptionMessage(operation, ex), ex);
        }
    }

    private static void InvokeNative(string operation, Action nativeCall)
    {
        NativeMethods.vfs_clear_last_error();
        try
        {
            nativeCall();
        }
        catch (Exception ex) when (ex is ExternalException or SEHException)
        {
            throw new InvalidOperationException(BuildNativeInvocationExceptionMessage(operation, ex), ex);
        }
    }

    private void OnLog(string message)
    {
        Trace.WriteLine("[VideoEngine]:" + message);
    }

    private VFS_OpenOptions BuildOpenOptions() => new()
    {
        use_hwaccel = _useHardwareAcceleration ? 1 : 0,
        prefer_gpu_resident_frames = _useGpuForFrames ? 1 : 0,
        require_cpu_readable_frames = 1,
        enable_audio = _enableAudio ? 1 : 0
    };

    public Task Open(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var format = (int)_format;
        var result = InvokeNative("vfs_open_fast_with_options", () =>
        {
            var options = BuildOpenOptions();
            var rc = NativeMethods.vfs_open_fast_with_options(_handle, path, format, in options, out var info);
            return (rc, info);
        });
        ThrowIfNativeFailed("vfs_open_fast_with_options", result.rc);

        cancellationToken.ThrowIfCancellationRequested();
        LoadFramesForCount((long)result.info.key_frame_count, cancellationToken);

        return Task.CompletedTask;
    }

    public Task<VideoInformation> OpenAndRetrieveMetadata(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var format = (int)_format;
        var result = InvokeNative("vfs_open_with_options", () =>
        {
            var options = BuildOpenOptions();
            var rc = NativeMethods.vfs_open_with_options(_handle, path, format, in options, out var info);
            return (rc, info);
        });
        ThrowIfNativeFailed("vfs_open_with_options", result.rc);

        cancellationToken.ThrowIfCancellationRequested();

        string deviceMake = string.Empty;
        string deviceModel = string.Empty;
        unsafe
        {
            deviceMake = NativeMethods.Utf8FixedToString(result.info.device_make, 128);
            deviceModel = NativeMethods.Utf8FixedToString(result.info.device_model, 128);
        }

        LoadFramesForCount((long)result.info.key_frame_count, cancellationToken);

        // Build managed info (FrameToPtsMappings left as sparse; we add keyframe pts as we see them)
        _info = new VideoInformation
        {
            Path = path,
            Width = result.info.width,
            Height = result.info.height,
            RotationDegrees = result.info.rotation_deg,
            Fps = result.info.fps,
            FrameCount = result.info.frame_count,
            TimeBase = (result.info.timebase_num, result.info.timebase_den),
            CreationTime = result.info.creation_time_unix_ms > 0 ? DateTimeOffset.FromUnixTimeMilliseconds(result.info.creation_time_unix_ms) : null,
            Duration = TimeSpan.FromMilliseconds(Math.Max(0, result.info.duration_ms)),
            DeviceMake = deviceMake,
            DeviceModel = deviceModel,
            Location = result.info.location_valid != 0
                ? (result.info.location_latitude,
                   result.info.location_longitude,
                   double.IsNaN(result.info.location_altitude) ? null : (double?)result.info.location_altitude)
                : null,
            HasAudio = result.info.has_audio != 0,
            AudioSampleRate = result.info.audio_sample_rate,
            AudioChannels = result.info.audio_channels
        };
        VideoInfo = _info;
        return Task.FromResult(_info);
    }

    public void Close()
    {
        try
        {
            if (_handle != nint.Zero)
            {
                InvokeNative("vfs_close", () => NativeMethods.vfs_close(_handle));
                ThrowIfNativeErrorPresent("vfs_close");
            }
        }
        catch { }

        _frameToPtsMappings = [];
        _info = null;
        VideoInfo = null;
    }

    public void RequestFrameRange(int startFrame, int count, CancellationToken cancellationToken = default)
    {
        using var registration = cancellationToken.Register(CancelPendingRequests);
        cancellationToken.ThrowIfCancellationRequested();
        InvokeNative("vfs_request_frames", () => NativeMethods.vfs_request_frames(_handle, startFrame, count));
        ThrowIfNativeErrorPresent("vfs_request_frames");
    }

    public void RequestKeyFrameSet(int[] indices, CancellationToken cancellationToken = default)
    {
        using var registration = cancellationToken.Register(CancelPendingRequests);
        cancellationToken.ThrowIfCancellationRequested();
        InvokeNative("vfs_request_keyframes_set", () => NativeMethods.vfs_request_keyframes_set(_handle, indices, indices.Length));
        ThrowIfNativeErrorPresent("vfs_request_keyframes_set");
    }

    public void RequestFrameSet(int[] indices, CancellationToken cancellationToken = default)
    {
        using var registration = cancellationToken.Register(CancelPendingRequests);
        cancellationToken.ThrowIfCancellationRequested();
        InvokeNative("vfs_request_frame_set", () =>
            NativeMethods.vfs_request_frame_set(
                _handle,
                indices,
                indices.Length));
        ThrowIfNativeErrorPresent("vfs_request_frame_set");
    }

    public void RequestAudioRange(int startFrame, int count, CancellationToken cancellationToken = default)
    {
        using var registration = cancellationToken.Register(CancelPendingRequests);
        cancellationToken.ThrowIfCancellationRequested();
        InvokeNative("vfs_request_audio_range", () => NativeMethods.vfs_request_audio_range(_handle, startFrame, count));
        ThrowIfNativeErrorPresent("vfs_request_audio_range");
    }

    public void SetPlaybackRate(double playbackRate)
    {
        InvokeNative("vfs_set_playback_rate", () => NativeMethods.vfs_set_playback_rate(_handle, playbackRate));
        ThrowIfNativeErrorPresent("vfs_set_playback_rate");
    }

    public void CancelPendingRequests()
    {
        if (_handle != nint.Zero)
        {
            InvokeNative("vfs_cancel_requests", () => NativeMethods.vfs_cancel_requests(_handle));
            ThrowIfNativeErrorPresent("vfs_cancel_requests");
        }
    }

    private void LoadFramesForCount(long count, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _frameToPtsMappings = [];
        var bufPts = new long[count];
        var bufIndex = new int[count];
        int r = InvokeNative("vfs_get_keyframes", () => NativeMethods.vfs_get_keyframes(_handle, bufPts, bufIndex));
        cancellationToken.ThrowIfCancellationRequested();
        ThrowIfNativeFailed("vfs_get_keyframes", r);
        for (var i = 0; i < bufPts.Length; i++)
        {
            _frameToPtsMappings.Add(bufIndex[i], bufPts[i]);
        }
    }

    private void OnNativeFrameReady(IntPtr engineHandle,
        int frameIndex,
        int pixelFormat,
        int width,
        int height,
        int stride0,
        IntPtr plane0, int plane0Size,
        IntPtr plane1, int plane1Size,
        IntPtr plane2, int plane2Size)
    {
        var frame = _frameFactory.Create(
            (PixelFormat)pixelFormat,
            _useGpuForFrames,
            width,
            height,
            stride0,
            plane0,
            plane0Size,
            plane1,
            plane1Size,
            plane2,
            plane2Size);
        OnFrameReady?.Invoke(this, (frameIndex, frame));
    }

    private void OnNativeAudioReady(IntPtr engineHandle,
        int frameIndex,
        int sampleRate,
        int channels,
        IntPtr pcm, int pcmSize)
    {
        var bytes = new byte[Math.Max(0, pcmSize)];
        if (pcmSize > 0 && pcm != IntPtr.Zero)
        {
            Marshal.Copy(pcm, bytes, 0, pcmSize);
        }

        OnAudioReady?.Invoke(this, (frameIndex, new AudioChunk(sampleRate, channels, bytes)));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try
        {
            if (_handle != nint.Zero)
            {
                // Same safe teardown sequence in Dispose as in Close
                InvokeNative("vfs_close", () => NativeMethods.vfs_close(_handle));
                ThrowIfNativeErrorPresent("vfs_close");
                InvokeNative("vfs_destroy", () => NativeMethods.vfs_destroy(_handle));
                ThrowIfNativeErrorPresent("vfs_destroy");
                _handle = nint.Zero;
            }
        }
        catch { /* swallow during dispose */ }
    }
}
