using FramePilot.Engine;

namespace FramePilot.Player.Internal.Frames;

internal sealed class BgraFrame : ICachedFrame
{
    private readonly byte[] _data;

    public int Width { get; }
    public int Height { get; }

    public BgraFrame(int width, int height, byte[] data)
    {
        Width = width;
        Height = height;
        _data = data;
    }

    bool ICachedFrame.IsOnGpu => false;

    void ICachedFrame.CopyToBgra(byte[] dst)
    {
        if (dst.Length < _data.Length)
        {
            throw new ArgumentException("Destination buffer too small.", nameof(dst));
        }

        Buffer.BlockCopy(_data, 0, dst, 0, _data.Length);
    }

    public void Dispose()
    {
    }
}
