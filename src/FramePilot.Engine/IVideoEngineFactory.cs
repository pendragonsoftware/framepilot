namespace FramePilot.Engine;

public interface IVideoEngineFactory
{
    IVideoEngine Create(PixelFormat format, bool useHardwareAcceleration, bool useGpuForFrames, bool enableAudio = true);
}
