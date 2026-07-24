using Microsoft.Extensions.DependencyInjection;
using FramePilot.Player.Ffmpeg.Windows;
using Xunit;

namespace FramePilot.Engine.Tests;

public sealed class CachedVideoEngineManagerTests
{
    [Fact]
    public void AddVideoEngine_RegistersCachedManagerAndClampsCacheBudget()
    {
        if (!NativeVideoTestAssets.TryConfigureNativeDependencies())
        {
            return;
        }

        var services = new ServiceCollection()
            .AddVideoEngine(PixelFormat.BGRA, useGpu: false, initialCacheBudgetMb: 16)
            .AddFfmpegWindowsVideoEngine()
            .BuildServiceProvider();

        using var scope = services.CreateScope();
        using var manager = scope.ServiceProvider.GetRequiredService<IVideoEngineManager>();

        Assert.False(manager.IsOpen);
        Assert.False(manager.IsGpuMode);
        Assert.False(manager.IsPlaying);
        Assert.Equal(16, manager.RequestedCacheBudgetMb);
        Assert.Equal(16, manager.EffectiveCacheBudgetMb);
        Assert.Equal(0, manager.CachedFrameCount);

        var budgetAppliedCount = 0;
        manager.OnCacheBudgetApplied += (_, _) => budgetAppliedCount++;

        manager.SetCacheBudgetMb(-8);

        Assert.Equal(0, manager.RequestedCacheBudgetMb);
        Assert.Equal(0, manager.EffectiveCacheBudgetMb);
        Assert.Equal(1, budgetAppliedCount);
    }

    [Fact]
    public void AddVideoEngine_ResolvedTwiceFromSameProvider_ReturnsIndependentManagers()
    {
        if (!NativeVideoTestAssets.TryConfigureNativeDependencies())
        {
            return;
        }

        // Mirrors how a typical MAUI app resolves services: directly from the root
        // provider, with no explicit scope per video. IVideoEngineManager/IVideoEngineFactory
        // must be Transient (not Scoped) for this to yield two independent managers instead of
        // silently sharing one - see the DI registrations in FramePilot.Engine/DependencyInjection.cs
        // and FramePilot.Player.Ffmpeg.Windows/DependencyInjection.cs.
        var provider = new ServiceCollection()
            .AddVideoEngine(PixelFormat.BGRA, useGpu: false, initialCacheBudgetMb: 16)
            .AddFfmpegWindowsVideoEngine()
            .BuildServiceProvider();

        using var first = provider.GetRequiredService<IVideoEngineManager>();
        using var second = provider.GetRequiredService<IVideoEngineManager>();

        Assert.NotSame(first, second);
        Assert.False(first.IsOpen);
        Assert.False(second.IsOpen);
    }

    [Fact]
    public async Task CachedManager_WithSampleVideo_OpensCachesAndRendersFrame()
    {
        if (!NativeVideoTestAssets.TryFindRunnableSampleVideo(out var sample))
        {
            return;
        }

        var services = new ServiceCollection()
            .AddVideoEngine(PixelFormat.BGRA, useGpu: false, initialCacheBudgetMb: 16)
            .AddFfmpegWindowsVideoEngine()
            .BuildServiceProvider();

        using var scope = services.CreateScope();
        using var manager = scope.ServiceProvider.GetRequiredService<IVideoEngineManager>();

        var opened = new TaskCompletionSource<VideoInformation>(TaskCreationOptions.RunContinuationsAsynchronously);
        var frameCached = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cachedFrames = new List<int>();

        manager.OnVideoOpened += (_, info) => opened.TrySetResult(info);
        manager.OnFrameCached += (_, frameIndex) =>
        {
            lock (cachedFrames)
            {
                cachedFrames.Add(frameIndex);
            }

            frameCached.TrySetResult(frameIndex);
        };

        await manager.Open(sample, TestContext.Current.CancellationToken);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var openedInfo = await opened.Task.WaitAsync(timeout.Token);
        var cachedFrameIndex = await frameCached.Task.WaitAsync(timeout.Token);

        Assert.True(manager.IsOpen);
        Assert.Same(openedInfo, manager.VideoInfo);
        Assert.Equal(sample, openedInfo.Path);
        Assert.True(openedInfo.FrameCount > 0);
        Assert.True(openedInfo.Width > 0);
        Assert.True(openedInfo.Height > 0);
        Assert.True(manager.CachedFrameCount > 0);

        using var renderer = new CapturingFrameRenderer();
        manager.RenderFrame(cachedFrameIndex, renderer);

        Assert.Equal(1, renderer.RenderCount);
        Assert.Equal(openedInfo.Width, renderer.Width);
        Assert.Equal(openedInfo.Height, renderer.Height);
        Assert.False(manager.IsFrameGpu(cachedFrameIndex));

        lock (cachedFrames)
        {
            Assert.Contains(cachedFrameIndex, cachedFrames);
        }
    }

    [Fact]
    public async Task SetCacheBudgetMb_WithOpenSampleVideo_ReappliesRequestedBudget()
    {
        if (!NativeVideoTestAssets.TryFindRunnableSampleVideo(out var sample))
        {
            return;
        }

        var services = new ServiceCollection()
            .AddVideoEngine(PixelFormat.BGRA, useGpu: false, initialCacheBudgetMb: 16)
            .AddFfmpegWindowsVideoEngine()
            .BuildServiceProvider();

        using var scope = services.CreateScope();
        using var manager = scope.ServiceProvider.GetRequiredService<IVideoEngineManager>();

        var budgetAppliedCount = 0;
        manager.OnCacheBudgetApplied += (_, _) => budgetAppliedCount++;

        await manager.Open(sample, TestContext.Current.CancellationToken);

        Assert.True(manager.IsOpen);
        Assert.NotNull(manager.VideoInfo);
        Assert.Equal(16, manager.RequestedCacheBudgetMb);
        Assert.True(manager.EffectiveCacheBudgetMb >= 0);
        Assert.True(budgetAppliedCount >= 1);

        manager.SetCacheBudgetMb(-4);

        Assert.Equal(0, manager.RequestedCacheBudgetMb);
        Assert.True(manager.EffectiveCacheBudgetMb >= 0);

        manager.SetCacheBudgetMb(32);

        Assert.Equal(32, manager.RequestedCacheBudgetMb);
        Assert.True(manager.EffectiveCacheBudgetMb >= 0);
        Assert.True(budgetAppliedCount >= 3);
    }


    [Fact]
    public async Task CachingDisabled_WithQuickfireRequests_DecodesOnlyLatestRequestedFrame()
    {
        if (!NativeVideoTestAssets.TryFindRunnableSampleVideo(out var sample))
        {
            return;
        }

        var services = new ServiceCollection()
            .AddVideoEngine(PixelFormat.BGRA, useGpu: false, initialCacheBudgetMb: 16, enableAudio: false, cachingEnabled: false)
            .AddFfmpegWindowsVideoEngine()
            .BuildServiceProvider();

        using var scope = services.CreateScope();
        using var manager = scope.ServiceProvider.GetRequiredService<IVideoEngineManager>();

        var cachedFrames = new List<int>();
        var latestFrameReady = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);

        await manager.Open(sample, TestContext.Current.CancellationToken);
        var latestFrame = Math.Min(12, Math.Max(0, manager.VideoInfo!.FrameCount - 1));

        manager.OnFrameCached += (_, frameIndex) =>
        {
            lock (cachedFrames)
            {
                cachedFrames.Add(frameIndex);
            }

            if (frameIndex == latestFrame)
            {
                latestFrameReady.TrySetResult(frameIndex);
            }
        };

        for (var frameIndex = 0; frameIndex <= latestFrame; frameIndex++)
        {
            manager.PopulateCache(frameIndex, TestContext.Current.CancellationToken);
        }

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var decodedFrame = await latestFrameReady.Task.WaitAsync(timeout.Token);

        Assert.False(manager.CachingEnabled);
        Assert.Equal(0, manager.EffectiveCacheBudgetMb);
        Assert.Equal(latestFrame, decodedFrame);
        Assert.Equal(1, manager.CachedFrameCount);

        using var renderer = new CapturingFrameRenderer();
        manager.RenderFrame(latestFrame, renderer);

        Assert.Equal(1, renderer.RenderCount);

        int cachedFrameEventCount;
        lock (cachedFrames)
        {
            cachedFrameEventCount = cachedFrames.Count;
        }

        manager.PopulateCache(latestFrame, TestContext.Current.CancellationToken);
        await Task.Delay(TimeSpan.FromMilliseconds(200), TestContext.Current.CancellationToken);

        lock (cachedFrames)
        {
            Assert.Equal(cachedFrameEventCount, cachedFrames.Count);
        }
    }

    private sealed class CapturingFrameRenderer : IFrameRenderer
    {
        public int RenderCount { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }

        public void Render(ICachedFrame frame)
        {
            RenderCount++;
            Width = frame.Width;
            Height = frame.Height;
        }

        public void Dispose()
        {
        }
    }
}
