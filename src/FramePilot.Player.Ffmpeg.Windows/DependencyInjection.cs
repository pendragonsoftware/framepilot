using Microsoft.Extensions.DependencyInjection;
using FramePilot.Engine;
using FramePilot.Player.Ffmpeg.Internal;

namespace FramePilot.Player.Ffmpeg.Windows;

public static class DependencyInjection
{
    public static IServiceCollection AddFfmpegWindowsVideoEngine(this IServiceCollection services)
    {
        Internal.NativeBootstrap.Init();
        services.AddTransient<IVideoEngineFactory, FfmpegVideoEngineFactory>();

        return services;
    }
}
