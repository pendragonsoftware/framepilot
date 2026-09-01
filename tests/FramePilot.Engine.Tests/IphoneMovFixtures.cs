using System.Diagnostics;

namespace FramePilot.Engine.Tests;

/// <summary>
/// Generates the iPhone-shaped MOV fixtures (HEVC 10-bit, HLG HDR, display-matrix
/// rotation, long GOPs, multi-track audio) with the FFmpeg CLI that ships in the
/// Windows runtime package. Fixtures are created once per test run into the test
/// output directory and reused; every helper returns null when the native engine
/// or the FFmpeg CLI is unavailable so callers can skip, matching the guard-and-
/// return style of the existing tests.
/// </summary>
internal static class IphoneMovFixtures
{
    private static readonly object Gate = new();

    public static string? HlgRed() => Generate("hlg_red.mov", (ffmpeg, output) =>
        RunFfmpeg(ffmpeg,
        [
            "-y", "-v", "error",
            "-f", "lavfi", "-i", "color=c=red:s=640x360:d=1:r=30",
            "-vf", "format=rgb24,zscale=pin=bt709:tin=iec61966-2-1:primaries=bt2020:transfer=arib-std-b67:matrix=bt2020nc:range=limited,format=yuv420p10le",
            "-c:v", "libx265", "-x265-params", "log-level=error",
            "-color_primaries", "bt2020", "-color_trc", "arib-std-b67", "-colorspace", "bt2020nc",
            "-tag:v", "hvc1", "-an", output,
        ]));

    public static string? Sdr10BitRed() => Generate("sdr10_red.mov", (ffmpeg, output) =>
        RunFfmpeg(ffmpeg,
        [
            "-y", "-v", "error",
            "-f", "lavfi", "-i", "color=c=red:s=640x360:d=1:r=30",
            "-vf", "format=yuv420p10le",
            "-c:v", "libx265", "-x265-params", "log-level=error",
            "-color_primaries", "bt709", "-color_trc", "bt709", "-colorspace", "bt709",
            "-tag:v", "hvc1", "-an", output,
        ]));

    /// <summary>
    /// Landscape clip whose left half is red and right half blue, remuxed with an
    /// iPhone-portrait display matrix (rotation of -90 degrees). Rendered upright,
    /// the red half must end up at the top.
    /// </summary>
    public static string? RotatedPortraitHalves() => Generate("halves_portrait.mov", (ffmpeg, output) =>
        LandscapeHalves(ffmpeg) is { } halves && RunFfmpeg(ffmpeg,
        [
            "-y", "-v", "error", "-display_rotation", "-90", "-i", halves, "-c", "copy", output,
        ]));

    /// <summary>HLG fixture with the same -90 degree display matrix, to prove tone mapping and rotation compose.</summary>
    public static string? RotatedHlgRed() => Generate("hlg_red_portrait.mov", (ffmpeg, output) =>
        HlgRed() is { } hlg && RunFfmpeg(ffmpeg,
        [
            "-y", "-v", "error", "-display_rotation", "-90", "-i", hlg, "-c", "copy", output,
        ]));

    /// <summary>
    /// 240-frame near-lossless 10-bit HEVC clip with a 120-frame GOP in which frame
    /// N is a flat grey of luma N, so any frame's identity is readable from its pixels.
    /// </summary>
    public static string? LongGopRamp() => Generate("longgop_ramp.mov", (ffmpeg, output) =>
        RunFfmpeg(ffmpeg,
        [
            "-y", "-v", "error",
            "-f", "lavfi", "-i", "color=c=black:s=96x96:d=8:r=30",
            "-vf", "geq=lum='clip(N,0,235)':cb=128:cr=128,format=yuv420p10le",
            "-c:v", "libx265", "-x265-params", "log-level=error:lossless=1:keyint=120:min-keyint=120:scenecut=0",
            "-tag:v", "hvc1", "-an", output,
        ]));

    /// <summary>Video plus two stereo AAC tracks, the first flagged as default (iPhone stereo + spatial layout).</summary>
    public static string? MultiTrackAudio() => Generate("multi_audio.mov", (ffmpeg, output) =>
        RunFfmpeg(ffmpeg,
        [
            "-y", "-v", "error",
            "-f", "lavfi", "-i", "color=c=green:s=96x96:d=2:r=30",
            "-f", "lavfi", "-i", "sine=frequency=440:duration=2",
            "-f", "lavfi", "-i", "sine=frequency=880:duration=2",
            "-map", "0:v", "-map", "1:a", "-map", "2:a",
            "-c:v", "libx265", "-x265-params", "log-level=error", "-tag:v", "hvc1",
            "-c:a", "aac", "-ac", "2",
            "-disposition:a:0", "default", "-disposition:a:1", "0",
            output,
        ]));

    private static string? LandscapeHalves(string ffmpeg) => Generate("halves_landscape.mov", (_, output) =>
        RunFfmpeg(ffmpeg,
        [
            "-y", "-v", "error",
            "-f", "lavfi", "-i", "color=c=blue:s=640x360:d=1:r=30",
            "-vf", "drawbox=x=0:y=0:w=320:h=360:color=red:t=fill,format=yuv420p",
            "-c:v", "libx265", "-x265-params", "log-level=error",
            "-tag:v", "hvc1", "-an", output,
        ]));

    private static string? Generate(string fileName, Func<string, string, bool> create)
    {
        if (!NativeVideoTestAssets.TryConfigureNativeDependencies() || !TryFindFfmpegCli(out var ffmpeg))
        {
            return null;
        }

        lock (Gate)
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "iphone-mov-fixtures");
            Directory.CreateDirectory(dir);
            var output = Path.Combine(dir, fileName);
            if (File.Exists(output))
            {
                return output;
            }

            return create(ffmpeg, output) && File.Exists(output) ? output : null;
        }
    }

    private static bool RunFfmpeg(string ffmpeg, string[] args)
    {
        var startInfo = new ProcessStartInfo(ffmpeg)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args)
        {
            startInfo.ArgumentList.Add(arg);
        }

        using var process = Process.Start(startInfo);
        if (process is null)
        {
            return false;
        }

        if (!process.WaitForExit(TimeSpan.FromSeconds(120)))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            return false;
        }

        return process.ExitCode == 0;
    }

    private static bool TryFindFfmpegCli(out string ffmpeg)
    {
        // The runtime package ships ffmpeg.exe next to the engine DLL.
        ffmpeg = Path.Combine(AppContext.BaseDirectory, "runtimes", "win-x64", "native", "ffmpeg.exe");
        if (IsRealExecutable(ffmpeg))
        {
            return true;
        }

        // Dev fallback: the full FFmpeg build inside the native project tree.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "native", "ffmpeg_videoengine", "ffmpeg", "bin", "ffmpeg.exe");
            if (IsRealExecutable(candidate))
            {
                ffmpeg = candidate;
                return true;
            }

            dir = dir.Parent;
        }

        return false;
    }

    // Guards against an un-hydrated Git LFS pointer standing in for the real binary.
    private static bool IsRealExecutable(string path) =>
        File.Exists(path) && new FileInfo(path).Length > 1024;
}
