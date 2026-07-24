namespace FramePilot.Engine.Internal.Frames;

internal class FrameFactory : IFrameFactory
{
    public virtual ICachedFrame Create(
        PixelFormat pixelFormat,
        bool _,
        int width,
        int height,
        int stride0,
        IntPtr plane0, int plane0Size,
        IntPtr plane1, int plane1Size,
        IntPtr plane2, int plane2Size)
    {
        switch ((PixelFormat)pixelFormat)
        {
            case PixelFormat.BGRA:
                return new BgraMemoryOwnerFrame(width, height, stride0, plane0, plane0Size);

            case PixelFormat.YUV420P:
                return new Yuv420pMemoryOwnerFrame(width, height, stride0, plane0, plane0Size, plane1, plane1Size, plane2, plane2Size);

            case PixelFormat.NV12:
                return new Nv12MemoryOwnerFrame(width, height, stride0, plane0, plane0Size, plane1, plane1Size);

            default:
                throw new ArgumentOutOfRangeException(nameof(pixelFormat), pixelFormat, "Unknown pixel format when creating frame.");
        }
    }

    public virtual ICachedFrame Create(PixelFormat pixelFormat, bool _, int width, int height, byte[] plane0, byte[] plane1, byte[] plane2)
    {
        return pixelFormat switch
        {
            PixelFormat.BGRA => new BgraMemoryOwnerFrame(width, height, plane0),
            PixelFormat.YUV420P => new Yuv420pMemoryOwnerFrame(width, height, plane0, plane1, plane2),
            PixelFormat.NV12 => new Nv12MemoryOwnerFrame(width, height, plane0, plane1),
            _ => throw new ArgumentOutOfRangeException(nameof(pixelFormat), pixelFormat, "Unknown pixel format when creating frame."),
        };
    }
}
