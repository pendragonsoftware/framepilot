using FramePilot.Engine;

namespace FramePilot.Player.Internal.Frames;

internal sealed class Nv12Frame : ICachedFrame
{
    private readonly byte[] _yPlane;
    private readonly byte[] _uvPlane;

    public int Width { get; }
    public int Height { get; }

    public Nv12Frame(int width, int height, byte[] yPlane, byte[] uvPlane)
    {
        Width = width;
        Height = height;
        _yPlane = yPlane;
        _uvPlane = uvPlane;
    }

    bool ICachedFrame.IsOnGpu => false;

    void ICachedFrame.CopyToBgra(byte[] dst)
    {
        int needed = Width * Height * 4;
        if (dst.Length < needed)
        {
            throw new ArgumentException("Destination buffer too small.", nameof(dst));
        }

        BgraConversion.Nv12ToBgra(_yPlane, _uvPlane, Width, Height, dst);
    }

    public void Dispose()
    {
    }
}
