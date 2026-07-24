using FramePilot.Engine;
using FramePilot.Player.Internal;
#if WINDOWS
using FramePilot.Player.Ffmpeg.Windows;
#elif MACCATALYST
using FramePilot.Player.Ffmpeg.MacCatalyst;
#endif

namespace FramePilot.Player;

public static class DependencyInjection
{
    public static MauiAppBuilder UseFramePilot(this MauiAppBuilder builder)
    {
        return builder.UseFramePilot(_ => { });
    }

    public static MauiAppBuilder UseFramePilot(this MauiAppBuilder builder, Action<VideoEngineConfiguration> configure)
    {
        var configuration = new VideoEngineConfiguration();
        configure(configuration);
#if WINDOWS
        builder.Services.AddFfmpegWindowsVideoEngine();
#elif MACCATALYST
        builder.Services.AddFfmpegMacCatalystVideoEngine();
#endif
        builder.Services.AddVideoEngine(
            configuration.PixelFormat,
            configuration.UseGpu,
            configuration.RamCacheBudgetMb,
            configuration.GpuCacheBudgetMb,
            configuration.EnableAudio,
            configuration.CachingEnabled);

        // TODO: mac and potentially other gpu implementations
        if (configuration.UseGpu)
        {
#if WINDOWS || MACCATALYST
            builder.Services.AddSingleton<IFrameFactory, GpuFrameFactory>();
#endif
        }

        builder.ConfigureMauiHandlers(handlers =>
        {
            handlers.UseFramePilotHandlers();
        });
        return builder;
    }

    private static IMauiHandlersCollection UseFramePilotHandlers(this IMauiHandlersCollection handlers)
    {
#if WINDOWS
        handlers.AddHandler(typeof(Viewer), typeof(Platforms.Windows.ViewerHandler));
#elif MACCATALYST
        handlers.AddHandler(typeof(Viewer), typeof(Platforms.MacCatalyst.ViewerHandler));
        handlers.AddHandler(typeof(Player), typeof(Platforms.MacCatalyst.PlayerHandler));
#endif
        return handlers;
    }
}
