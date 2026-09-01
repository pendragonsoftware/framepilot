using Microsoft.Extensions.DependencyInjection;
using FramePilot.Player.Ffmpeg.Windows;
using Xunit;

namespace FramePilot.Engine.Tests;

/// <summary>
/// Regression tests for the iPhone-recorded MOV hazards: HEVC 10-bit through the
/// software and hardware decode paths, HLG/Dolby Vision HDR tone mapping to SDR,
/// display-matrix rotation, frame-accurate seeks across long GOPs, and multi-track
/// audio selection. Fixtures are generated with the bundled FFmpeg CLI (see
/// <see cref="IphoneMovFixtures"/>); each test returns early when the native engine
/// or the CLI is unavailable, matching the existing tests' skip style.
/// </summary>
public sealed class IphoneMovCompatibilityTests
{
    private static readonly TimeSpan DecodeTimeout = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task HlgHevc10Bit_SoftwareDecode_TonemapsToSaturatedSdr()
    {
        if (IphoneMovFixtures.HlgRed() is not { } fixture)
        {
            return;
        }

        var (info, bgra) = await DecodeFrame(fixture, frameIndex: 0, useHwAccel: false);

        Assert.Equal(640, info.Width);
        Assert.Equal(360, info.Height);
        AssertSaturatedRed(bgra, info.Width, info.Height);
    }

    [Fact]
    public async Task HlgHevc10Bit_HardwareAccelRequested_TonemapsOrFallsBackToSoftware()
    {
        if (IphoneMovFixtures.HlgRed() is not { } fixture)
        {
            return;
        }

        // Whether D3D11VA engages (frames arrive as P010 and are downloaded) or
        // device creation fails and the decoder falls back to software, the
        // output must be identical: tone-mapped SDR at the source dimensions.
        var (info, bgra) = await DecodeFrame(fixture, frameIndex: 0, useHwAccel: true);

        Assert.Equal(640, info.Width);
        Assert.Equal(360, info.Height);
        AssertSaturatedRed(bgra, info.Width, info.Height);
    }

    [Fact]
    public async Task Hevc10BitSdr_DecodesOnBothPaths_WithoutColorShift()
    {
        if (IphoneMovFixtures.Sdr10BitRed() is not { } fixture)
        {
            return;
        }

        foreach (var useHwAccel in new[] { false, true })
        {
            var (info, bgra) = await DecodeFrame(fixture, frameIndex: 0, useHwAccel);

            Assert.Equal(640, info.Width);
            Assert.Equal(360, info.Height);

            // SDR BT.709 red must not be tone-mapped or washed out on either path.
            var (b, g, r) = PixelAt(bgra, info.Width, info.Width / 2, info.Height / 2);
            Assert.True(r >= 200, $"Expected saturated red, got R={r} (hwaccel={useHwAccel})");
            Assert.True(g <= 60 && b <= 60, $"Expected low G/B, got G={g} B={b} (hwaccel={useHwAccel})");
        }
    }

    [Fact]
    public async Task PortraitDisplayMatrix_SwapsDimensionsAndRendersUpright()
    {
        if (IphoneMovFixtures.RotatedPortraitHalves() is not { } fixture)
        {
            return;
        }

        var (info, bgra) = await DecodeFrame(fixture, frameIndex: 0, useHwAccel: false);

        // iPhone portrait: stored 640x360 landscape plus a -90 degree display
        // matrix. The engine reports the rotated (display) dimensions.
        Assert.Equal(90, info.RotationDegrees);
        Assert.Equal(360, info.Width);
        Assert.Equal(640, info.Height);

        // The landscape source is red on the left, blue on the right; rendered
        // upright the red half is on top (matches ffmpeg's own autorotation).
        var (topB, _, topR) = PixelAt(bgra, info.Width, info.Width / 2, 5);
        var (botB, _, botR) = PixelAt(bgra, info.Width, info.Width / 2, info.Height - 6);
        Assert.True(topR >= 150 && topB <= 80, $"Expected red at top, got R={topR} B={topB}");
        Assert.True(botB >= 150 && botR <= 80, $"Expected blue at bottom, got R={botR} B={botB}");
    }

    [Fact]
    public async Task RotatedHlg_TonemapAndRotationCompose()
    {
        if (IphoneMovFixtures.RotatedHlgRed() is not { } fixture)
        {
            return;
        }

        var (info, bgra) = await DecodeFrame(fixture, frameIndex: 0, useHwAccel: false);

        Assert.Equal(360, info.Width);
        Assert.Equal(640, info.Height);
        AssertSaturatedRed(bgra, info.Width, info.Height);
    }

    [Theory]
    [InlineData(30)]   // inside the first GOP
    [InlineData(100)]  // deep inside the first GOP, far from keyframe 0
    [InlineData(130)]  // shortly after the keyframe at 120
    public async Task LongGopHevc_SeekIsFrameAccurate(int frameIndex)
    {
        if (IphoneMovFixtures.LongGopRamp() is not { } fixture)
        {
            return;
        }

        // Fixture: frame N is a flat grey of luma N (GOP length 120, lossless), so
        // the decoded pixels identify exactly which frame a seek landed on.
        var (info, bgra) = await DecodeFrame(fixture, frameIndex, useHwAccel: false);

        var (b, g, r) = PixelAt(bgra, info.Width, info.Width / 2, info.Height / 2);
        var expected = (int)Math.Round((frameIndex - 16) * 255.0 / 219.0);

        Assert.True(Math.Abs(r - g) <= 6 && Math.Abs(g - b) <= 6,
            $"Expected a grey frame, got B={b} G={g} R={r} (smeared/garbage frame after seek?)");
        Assert.True(Math.Abs(r - expected) <= 4,
            $"Seek to frame {frameIndex} rendered luma {r}, expected ~{expected} - not frame accurate");
    }

    [Fact]
    public async Task MultiTrackAudioMov_PicksDefaultStereoTrackAndDecodes()
    {
        if (IphoneMovFixtures.MultiTrackAudio() is not { } fixture)
        {
            return;
        }

        var provider = BuildProvider();
        try
        {
            using var engine = provider.GetRequiredService<IVideoEngineFactory>()
                .Create(PixelFormat.BGRA, useHardwareAcceleration: false, useGpuForFrames: false);

            var info = await engine.OpenAndRetrieveMetadata(fixture, TestContext.Current.CancellationToken);

            Assert.True(info.HasAudio);
            Assert.Equal(48000, info.AudioSampleRate);
            Assert.Equal(2, info.AudioChannels);

            var firstChunk = new TaskCompletionSource<AudioChunk>(TaskCreationOptions.RunContinuationsAsynchronously);
            engine.OnAudioReady += (_, payload) =>
            {
                if (payload.Audio.Pcm.Length > 0)
                {
                    firstChunk.TrySetResult(payload.Audio);
                }
            };

            engine.RequestAudioRange(0, 10, TestContext.Current.CancellationToken);

            using var timeout = new CancellationTokenSource(DecodeTimeout);
            var chunk = await firstChunk.Task.WaitAsync(timeout.Token);

            Assert.Equal(48000, chunk.SampleRate);
            Assert.Equal(2, chunk.Channels);
            Assert.True(chunk.Pcm.Length > 0);
        }
        finally
        {
            await provider.DisposeAsync();
        }
    }

    /// <summary>
    /// Opt-in check against a real iPhone Dolby Vision profile 8.4 clip: set
    /// FRAMEPILOT_DV84_CLIP to the clip's path. Verifies the HLG base layer decodes
    /// (no failure on the DV RPU) and the output is not the profile-tint failure
    /// mode where green floods the image.
    /// </summary>
    [Fact]
    public async Task DolbyVision84RealClip_DecodesBaseLayerWithoutTint()
    {
        var clip = Environment.GetEnvironmentVariable("FRAMEPILOT_DV84_CLIP");
        if (string.IsNullOrWhiteSpace(clip) || !File.Exists(clip) ||
            !NativeVideoTestAssets.TryConfigureNativeDependencies())
        {
            return;
        }

        var (info, bgra) = await DecodeFrame(clip, frameIndex: 0, useHwAccel: false);

        Assert.True(info.Width > 0 && info.Height > 0);

        long sumR = 0, sumG = 0, sumB = 0;
        var pixels = info.Width * info.Height;
        for (var i = 0; i < pixels; i++)
        {
            sumB += bgra[i * 4];
            sumG += bgra[i * 4 + 1];
            sumR += bgra[i * 4 + 2];
        }

        var avgR = sumR / (double)pixels;
        var avgG = sumG / (double)pixels;
        var avgB = sumB / (double)pixels;
        Assert.False(avgG > 1.8 * avgR && avgG > 1.8 * avgB,
            $"Frame is flooded with green (avg R={avgR:F0} G={avgG:F0} B={avgB:F0}) - Dolby Vision tint?");
    }

    private static ServiceProvider BuildProvider() => new ServiceCollection()
        .AddVideoEngine(PixelFormat.BGRA, useGpu: false, initialCacheBudgetMb: 16)
        .AddFfmpegWindowsVideoEngine()
        .BuildServiceProvider();

    private static async Task<(VideoInformation Info, byte[] Bgra)> DecodeFrame(string path, int frameIndex, bool useHwAccel)
    {
        var provider = BuildProvider();
        try
        {
            using var engine = provider.GetRequiredService<IVideoEngineFactory>()
                .Create(PixelFormat.BGRA, useHwAccel, useGpuForFrames: false, enableAudio: false);

            var info = await engine.OpenAndRetrieveMetadata(path, TestContext.Current.CancellationToken);

            var decoded = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
            engine.OnFrameReady += (_, payload) =>
            {
                if (payload.FrameIndex != frameIndex)
                {
                    payload.Frame.Dispose();
                    return;
                }

                using var frame = payload.Frame;
                var bytes = new byte[frame.Width * frame.Height * 4];
                frame.CopyToBgra(bytes);
                decoded.TrySetResult(bytes);
            };

            engine.RequestFrameSet([frameIndex], TestContext.Current.CancellationToken);

            using var timeout = new CancellationTokenSource(DecodeTimeout);
            var bgra = await decoded.Task.WaitAsync(timeout.Token);
            return (info, bgra);
        }
        finally
        {
            await provider.DisposeAsync();
        }
    }

    private static (byte B, byte G, byte R) PixelAt(byte[] bgra, int width, int x, int y)
    {
        var offset = (y * width + x) * 4;
        return (bgra[offset], bgra[offset + 1], bgra[offset + 2]);
    }

    /// <summary>
    /// The HLG fixtures encode sRGB red converted honestly to BT.2020 HLG; the
    /// engine's tone-map chain returns it as roughly (157, 6, 4) RGB, while the
    /// old washed-out path (BT.2020 read as BT.709) gave (136, 53, 28).
    /// </summary>
    private static void AssertSaturatedRed(byte[] bgra, int width, int height)
    {
        var (b, g, r) = PixelAt(bgra, width, width / 2, height / 2);
        Assert.True(r >= 140, $"Expected tone-mapped red >= 140, got R={r} (washed out?)");
        Assert.True(g <= 40 && b <= 40, $"Expected low G/B after tone mapping, got G={g} B={b}");
        Assert.True(r - Math.Max(g, b) >= 100, $"Expected saturated red, got B={b} G={g} R={r}");
    }
}
