using FramePilot.Engine;

namespace FramePilot.Player.Internal.Frames;

internal sealed class Yuv420pFrame : ICachedFrame
{
    private readonly byte[] _yPlane;
    private readonly byte[] _uPlane;
    private readonly byte[] _vPlane;

    public int Width { get; }
    public int Height { get; }

    public Yuv420pFrame(int width, int height, byte[] yPlane, byte[] uPlane, byte[] vPlane)
    {
        Width = width;
        Height = height;
        _yPlane = yPlane;
        _uPlane = uPlane;
        _vPlane = vPlane;
    }

    bool ICachedFrame.IsOnGpu => false;

    void ICachedFrame.CopyToBgra(byte[] dst)
    {
        int needed = Width * Height * 4;
        if (dst.Length < needed)
        {
            throw new ArgumentException("Destination buffer too small.", nameof(dst));
        }

        BgraConversion.Yuv420pToBgra(_yPlane, _uPlane, _vPlane, Width, Height, dst);
    }

    public void Dispose()
    {
    }
}
