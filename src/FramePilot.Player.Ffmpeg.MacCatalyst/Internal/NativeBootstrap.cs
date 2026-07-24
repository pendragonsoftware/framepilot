using System.Runtime.InteropServices;

namespace FramePilot.Player.Ffmpeg.Internal;

internal static class NativeBootstrap
{
    private static readonly string NativeRid = GetNativeRid();
    private static readonly object Gate = new();
    private static readonly List<IntPtr> LoadedHandles = [];
    private static bool _initialized;
    private static IntPtr _bridgeHandle;

    public static void Init()
    {
        lock (Gate)
        {
            if (_initialized)
            {
                return;
            }

            if (!OperatingSystem.IsMacCatalyst())
            {
                throw new PlatformNotSupportedException("The FFmpeg video engine package only supports Mac Catalyst.");
            }

            var nativeDir = FindNativeDirectory();

            LoadRequired(nativeDir, "libavutil.60.dylib", "libavutil.dylib");
            LoadRequired(nativeDir, "libswresample.6.dylib", "libswresample.dylib");
            LoadRequired(nativeDir, "libswscale.9.dylib", "libswscale.dylib");
            LoadRequired(nativeDir, "libavcodec.62.dylib", "libavcodec.dylib");
            LoadRequired(nativeDir, "libavformat.62.dylib", "libavformat.dylib");
            LoadRequired(nativeDir, "libavfilter.11.dylib", "libavfilter.dylib");
            LoadOptional(nativeDir, "libavdevice.62.dylib", "libavdevice.dylib");

            _bridgeHandle = LoadRequired(nativeDir, "libffmpeg_videoengine.dylib", "ffmpeg_videoengine.dylib");
            NativeLibrary.SetDllImportResolver(typeof(NativeMethods).Assembly, ResolveNativeLibrary);
            _initialized = true;
        }
    }

    private static string FindNativeDirectory()
    {
        var baseDir = AppContext.BaseDirectory;
        var assemblyDir = Path.GetDirectoryName(typeof(NativeBootstrap).Assembly.Location);

        var candidates = new[]
        {
            baseDir,
            Path.Combine(baseDir, "runtimes", NativeRid, "native"),
            assemblyDir,
            assemblyDir is null ? null : Path.Combine(assemblyDir, "runtimes", NativeRid, "native"),
        };

        foreach (var candidate in candidates
                     .Where(static x => !string.IsNullOrWhiteSpace(x))
                     .Distinct(StringComparer.Ordinal))
        {
            if (HasAny(candidate!, "libffmpeg_videoengine.dylib", "ffmpeg_videoengine.dylib"))
            {
                return candidate!;
            }
        }

        throw new DirectoryNotFoundException(
            $"Could not find libffmpeg_videoengine.dylib. Expected it in the app output directory or runtimes/{NativeRid}/native.");
    }

    private static string GetNativeRid()
    {
        return RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => "maccatalyst-x64",
            Architecture.Arm64 => "maccatalyst-arm64",
            var architecture => throw new PlatformNotSupportedException(
                $"The FFmpeg video engine package does not support Mac Catalyst {architecture} processes.")
        };
    }

    private static bool HasAny(string directory, params string[] fileNames)
    {
        return fileNames.Any(fileName => File.Exists(Path.Combine(directory, fileName)));
    }

    private static IntPtr LoadRequired(string directory, params string[] fileNames)
    {
        foreach (var fileName in fileNames)
        {
            var fullPath = Path.Combine(directory, fileName);
            if (File.Exists(fullPath))
            {
                var handle = NativeLibrary.Load(fullPath);
                LoadedHandles.Add(handle);
                return handle;
            }
        }

        throw new FileNotFoundException(
            $"Native dependency not found. Checked: {string.Join(", ", fileNames.Select(fileName => Path.Combine(directory, fileName)))}");
    }

    private static void LoadOptional(string directory, params string[] fileNames)
    {
        foreach (var fileName in fileNames)
        {
            var fullPath = Path.Combine(directory, fileName);
            if (File.Exists(fullPath))
            {
                var handle = NativeLibrary.Load(fullPath);
                LoadedHandles.Add(handle);
                return;
            }
        }
    }

    private static IntPtr ResolveNativeLibrary(string libraryName, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath)
    {
        return libraryName.Equals("ffmpeg_videoengine", StringComparison.OrdinalIgnoreCase)
            ? _bridgeHandle
            : IntPtr.Zero;
    }
}
