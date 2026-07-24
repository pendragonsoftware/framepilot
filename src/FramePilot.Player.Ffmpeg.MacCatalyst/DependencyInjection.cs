using Microsoft.Extensions.DependencyInjection;
using FramePilot.Engine;
using FramePilot.Player.Ffmpeg.Internal;

namespace FramePilot.Player.Ffmpeg.MacCatalyst;

public static class DependencyInjection
{
    public static IServiceCollection AddFfmpegMacCatalystVideoEngine(this IServiceCollection services)
    {
        NativeBootstrap.Init();
        services.AddTransient<IVideoEngineFactory, FfmpegVideoEngineFactory>();

        return services;
    }
}
