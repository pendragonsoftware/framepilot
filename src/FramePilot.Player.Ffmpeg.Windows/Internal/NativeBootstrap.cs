using System.Runtime.InteropServices;

namespace FramePilot.Player.Ffmpeg.Windows.Internal;

internal static class NativeBootstrap
{
    private const string NativeRid = "win-x64";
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

            if (!OperatingSystem.IsWindows())
            {
                throw new PlatformNotSupportedException("The FFmpeg video engine package only supports Windows.");
            }

            if (RuntimeInformation.ProcessArchitecture != Architecture.X64)
            {
                throw new PlatformNotSupportedException(
                    $"The FFmpeg video engine package currently ships {NativeRid} native assets only. " +
                    $"Current process architecture is {RuntimeInformation.ProcessArchitecture}.");
            }

            var nativeDir = FindNativeDirectory();

            Load(Path.Combine(nativeDir, "avutil-60.dll"));
            Load(Path.Combine(nativeDir, "swresample-6.dll"));
            Load(Path.Combine(nativeDir, "swscale-9.dll"));
            Load(Path.Combine(nativeDir, "avcodec-62.dll"));
            Load(Path.Combine(nativeDir, "avformat-62.dll"));
            Load(Path.Combine(nativeDir, "avfilter-11.dll"));
            LoadIfPresent(Path.Combine(nativeDir, "avdevice-62.dll"));

            _bridgeHandle = Load(Path.Combine(nativeDir, "ffmpeg_videoengine.dll"));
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
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(Path.Combine(candidate!, "ffmpeg_videoengine.dll")))
            {
                return candidate!;
            }
        }

        throw new DirectoryNotFoundException(
            $"Could not find ffmpeg_videoengine.dll. Expected it in the application output directory or runtimes/{NativeRid}/native.");
    }

    private static IntPtr Load(string fullPath)
    {
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Native dependency not found", fullPath);
        }

        var handle = NativeLibrary.Load(fullPath);
        LoadedHandles.Add(handle);
        return handle;
    }

    private static void LoadIfPresent(string fullPath)
    {
        if (File.Exists(fullPath))
        {
            Load(fullPath);
        }
    }

    private static IntPtr ResolveNativeLibrary(string libraryName, System.Reflection.Assembly assembly, DllImportSearchPath? searchPath)
    {
        return libraryName.Equals("ffmpeg_videoengine", StringComparison.OrdinalIgnoreCase)
            ? _bridgeHandle
            : IntPtr.Zero;
    }
}
