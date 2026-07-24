using System.Runtime.InteropServices;

namespace FramePilot.Engine.Tests;

internal static class NativeVideoTestAssets
{
    public static bool TryConfigureNativeDependencies()
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ||
            RuntimeInformation.ProcessArchitecture != Architecture.X64)
        {
            return false;
        }

        return File.Exists(GetNativeDllPath());
    }

    public static bool TryFindRunnableSampleVideo(out string sample)
    {
        sample = string.Empty;

        if (!TryConfigureNativeDependencies())
        {
            return false;
        }

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "NativeVideo", "tests", "fixtures", "clips", "baseline_cavlc.mp4");
            if (File.Exists(candidate))
            {
                sample = candidate;
                return true;
            }

            candidate = Path.Combine(
                dir.FullName,
                "FfmpegWasm",
                "src",
                "FfmpegWasm.Blazor.Sample",
                "wwwroot",
                "sample-videos",
                "baseline_cavlc.mp4");
            if (File.Exists(candidate))
            {
                sample = candidate;
                return true;
            }

            dir = dir.Parent;
        }

        return false;
    }

    private static string GetNativeDllPath() =>
        Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory,
            "runtimes",
            "win-x64",
            "native",
            "ffmpeg_videoengine.dll"));
}
