using Microsoft.Extensions.DependencyInjection;
using FramePilot.Engine.Internal;
using FramePilot.Engine.Internal.Frames;

namespace FramePilot.Engine;

public static class DependencyInjection
{
    public static IServiceCollection AddVideoEngine(this IServiceCollection services,
        PixelFormat pixelFormat = PixelFormat.YUV420P,
        bool useGpu = true,
        int initialCacheBudgetMb = 256,
        int? initialGpuCacheBudgetMb = null,
        bool enableAudio = true,
        bool cachingEnabled = true)
    {
        services.AddSingleton<IFrameFactory, FrameFactory>();
        services.AddTransient<IVideoEngineManager>(sp =>
        {
            return new VideoEngineManager(
                sp.GetRequiredService<IVideoEngineFactory>(),
                pixelFormat,
                useGpu,
                initialCacheBudgetMb,
                initialGpuCacheBudgetMb ?? initialCacheBudgetMb,
                enableAudio,
                cachingEnabled);
        });

        return services;
    }
}
