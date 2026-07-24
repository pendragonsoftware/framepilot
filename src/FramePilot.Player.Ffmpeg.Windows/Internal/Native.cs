using System.Runtime.InteropServices;

namespace FramePilot.Player.Ffmpeg.Internal;

[StructLayout(LayoutKind.Sequential, Pack = 8)]
unsafe struct VFS_VideoInfo
{
    public int width;
    public int height;
    public int stride;
    public ulong key_frame_count;
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
struct VFS_OpenOptions
{
    public int use_hwaccel;
    public int prefer_gpu_resident_frames;
    public int require_cpu_readable_frames;
    public int enable_audio;
}

[StructLayout(LayoutKind.Sequential, Pack = 8)]
unsafe struct VFS_FullVideoInfo
{
    public int width;
    public int height;
    public int stride;

    public int rotation_deg;
    public double fps;
    public int frame_count;
    public int timebase_num;
    public int timebase_den;

    public long duration_ms;
    public long creation_time_unix_ms;

    public int location_valid;
    public double location_longitude;
    public double location_latitude;
    public double location_altitude;

    public fixed byte device_make[128];
    public fixed byte device_model[128];

    public ulong key_frame_count;

    public int has_audio;
    public int audio_sample_rate;
    public int audio_channels;
    public int audio_timebase_num;
    public int audio_timebase_den;
}

internal static class NativeMethods
{
    private const string Dll = "ffmpeg_videoengine";

    internal static unsafe string Utf8FixedToString(byte* p, int cap)
    {
        int len = 0; while (len < cap && p[len] != 0) len++;
        return System.Text.Encoding.UTF8.GetString(p, len);
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void EngineFrameReadyCallback(
        IntPtr engineHandle,
        int frameIndex,
        int pixelFormat,
        int width,
        int height,
        int stride, // luma (or BGRA) stride in bytes per row
        IntPtr plane0, int plane0Size,
        IntPtr plane1, int plane1Size,
        IntPtr plane2, int plane2Size);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void EngineGpuFrameReadyCallback(
        IntPtr engineHandle,
        int frameIndex,
        int pixelFormat,
        int width,
        int height,
        IntPtr nativeFrameHandle,
        IntPtr textureHandle,
        int textureArrayIndex);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void EngineAudioReadyCallback(
        IntPtr engineHandle,
        int frameIndex,
        int sampleRate,
        int channels,
        IntPtr pcm, int pcmSize);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr vfs_create(EngineFrameReadyCallback frameCb, EngineAudioReadyCallback audioCb);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr vfs_create_with_gpu_callback(EngineFrameReadyCallback frameCb, EngineAudioReadyCallback audioCb, EngineGpuFrameReadyCallback gpuFrameCb);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void vfs_destroy(IntPtr h);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int vfs_open(IntPtr h, string path, int pixelFormat, int useHwAccel, int enableAudio, out VFS_FullVideoInfo info);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int vfs_open_with_options(IntPtr h, string path, int pixelFormat, in VFS_OpenOptions options, out VFS_FullVideoInfo info);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern int vfs_get_keyframes(
        IntPtr h,
        [Out] long[] pts_out,
        [Out] int[] frame_out);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int vfs_open_fast(IntPtr h, string path, int pixelFormat, int useHwAccel, int enableAudio, out VFS_VideoInfo info);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Ansi)]
    internal static extern int vfs_open_fast_with_options(IntPtr h, string path, int pixelFormat, in VFS_OpenOptions options, out VFS_VideoInfo info);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void vfs_close(IntPtr h);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void vfs_cancel_requests(IntPtr engineHandle);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void vfs_request_frames(
        IntPtr engineHandle,
        int startFrame,
        int count);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void vfs_request_keyframes_set(
        IntPtr engineHandle,
        int[] frameIndices,
        int frameCount);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void vfs_request_frame_set(
        IntPtr engineHandle,
        int[] frameIndices,
        int frameCount);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void vfs_request_audio_range(
        IntPtr engineHandle,
        int startFrame,
        int count);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void vfs_release_gpu_frame(IntPtr frameHandle);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void vfs_set_playback_rate(
        IntPtr engineHandle,
        double playbackRate);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void LogCallback(string message);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void vfs_set_log_callback(LogCallback cb);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern IntPtr vfs_get_last_error();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    internal static extern void vfs_clear_last_error();

    internal static string? GetLastError()
    {
        var ptr = vfs_get_last_error();
        if (ptr == IntPtr.Zero)
        {
            return null;
        }

        return Marshal.PtrToStringUTF8(ptr);
    }
}
