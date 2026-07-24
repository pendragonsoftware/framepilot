using FramePilot.Engine;

namespace FramePilot.Player.Ffmpeg.Internal;

internal class FfmpegVideoEngineFactory(IFrameFactory frameFactory) : IVideoEngineFactory
{
    public IVideoEngine Create(PixelFormat format, bool useHardwareAcceleration, bool useGpuForFrames, bool enableAudio = true)
    {
        return new FfmpegVideoEngine(format, useHardwareAcceleration, useGpuForFrames, frameFactory, enableAudio);
    }
}
