namespace FramePilot.Engine;

public interface IFrameFactory
{
    ICachedFrame Create(
        PixelFormat pixelFormat,
        bool useGpu,
        int width,
        int height,
        int stride0,
        IntPtr plane0, int plane0Size,
        IntPtr plane1, int plane1Size,
        IntPtr plane2, int plane2Size);

    ICachedFrame Create(
        PixelFormat pixelFormat,
        bool useGpu,
        int width,
        int height,
        byte[] plane0,
        byte[] plane1,
        byte[] plane2);
}