using System.Buffers;
using System.Runtime.InteropServices;

namespace FramePilot.Engine;

internal sealed class BgraMemoryOwnerFrame : IDisposable, ICachedFrame
{
    private IMemoryOwner<byte> _data;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public int Stride { get; private set; }
    public int DataSize { get; private set; }

    public bool IsOnGpu => false;

    public BgraMemoryOwnerFrame(int width, int height, int stride0, IntPtr plane0, int plane0Size)
    {
        Width = width;
        Height = height;
        Stride = stride0;
        DataSize = plane0Size;

        _data = MemoryPool<byte>.Shared.Rent(plane0Size);
        CopyFromUnmanaged(plane0, _data, plane0Size);
    }

    public BgraMemoryOwnerFrame(int width, int height, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);

        Width = width;
        Height = height;
        Stride = width * 4;
        DataSize = data.Length;

        _data = MemoryPool<byte>.Shared.Rent(data.Length);
        data.CopyTo(_data.Memory.Span);
    }

    public void CopyToBgra(byte[] dst)
    {
        var srcBytes = DataSize;
        var src = _data.Memory.Span.Slice(0, DataSize);

        int w = Width, h = Height;
        int srcStride = Stride;
        int tightStride = w * 4;

        if (srcStride == 0) srcStride = tightStride;
        if (srcStride == tightStride && srcBytes == tightStride * h)
        {
            src.CopyTo(dst);
            return;
        }

        for (int y = 0; y < h; y++)
        {
            var rowSrc = src.Slice(y * srcStride, tightStride);
            rowSrc.CopyTo(dst.AsSpan(y * tightStride, tightStride));
        }
    }

    public void Dispose()
    {
        _data?.Dispose();
    }

    private static unsafe void CopyFromUnmanaged(IntPtr source, IMemoryOwner<byte> destination, int count)
    {
        if (count <= 0) return;

        fixed (byte* dst = destination.Memory.Span)
        {
            Buffer.MemoryCopy(source.ToPointer(), dst, destination.Memory.Length, count);
        }
    }
}
