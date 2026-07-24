using System.Buffers;
using System.Runtime.InteropServices;
using FramePilot.Engine.Internal.Renderers;

namespace FramePilot.Engine;

internal sealed class Yuv420pMemoryOwnerFrame : IDisposable, ICachedFrame
{
    private IMemoryOwner<byte> _y = null!;
    private IMemoryOwner<byte> _u = null!;
    private IMemoryOwner<byte> _v = null!;

    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>Stride (bytes per row) for plane 0/1/2.</summary>
    public int StrideY { get; private set; }
    public int StrideU { get; private set; }
    public int StrideV { get; private set; }

    /// <summary>Total valid bytes in each plane.</summary>
    public int YSize { get; private set; }
    public int USize { get; private set; }
    public int VSize { get; private set; }

    public bool IsOnGpu => false;

    public Yuv420pMemoryOwnerFrame(int width, int height, int stride0,
        IntPtr plane0, int plane0Size, IntPtr plane1, int plane1Size, IntPtr plane2, int plane2Size)
    {
        // YUV420P: each chroma plane height = H/2, size = uStride * (H/2) and vStride * (H/2)
        int h2 = Math.Max(1, height / 2);
        var stride1 = plane1Size > 0 ? plane1Size / h2 : 0; // U stride
        var stride2 = plane2Size > 0 ? plane2Size / h2 : 0; // V stride

        Width = width;
        Height = height;

        _y = MemoryPool<byte>.Shared.Rent(plane0Size);
        CopyFromUnmanaged(plane0, _y, plane0Size);
        StrideY = stride0;
        YSize = plane0Size;

        _u = MemoryPool<byte>.Shared.Rent(plane1Size);
        CopyFromUnmanaged(plane1, _u, plane1Size);
        StrideU = stride1;
        USize = plane1Size;

        _v = MemoryPool<byte>.Shared.Rent(plane2Size);
        CopyFromUnmanaged(plane2, _v, plane2Size);
        StrideV = stride2;
        VSize = plane2Size;
    }

    public Yuv420pMemoryOwnerFrame(int width, int height, byte[] yPlane, byte[] uPlane, byte[] vPlane)
    {
        ArgumentNullException.ThrowIfNull(yPlane);
        ArgumentNullException.ThrowIfNull(uPlane);
        ArgumentNullException.ThrowIfNull(vPlane);

        Width = width;
        Height = height;
        StrideY = width;
        StrideU = Math.Max(1, width / 2);
        StrideV = Math.Max(1, width / 2);
        YSize = yPlane.Length;
        USize = uPlane.Length;
        VSize = vPlane.Length;

        _y = MemoryPool<byte>.Shared.Rent(yPlane.Length);
        yPlane.CopyTo(_y.Memory.Span);

        _u = MemoryPool<byte>.Shared.Rent(uPlane.Length);
        uPlane.CopyTo(_u.Memory.Span);

        _v = MemoryPool<byte>.Shared.Rent(vPlane.Length);
        vPlane.CopyTo(_v.Memory.Span);
    }

    public void Dispose()
    {
        _y?.Dispose();
        _u?.Dispose();
        _v?.Dispose();
    }

    private static unsafe void CopyFromUnmanaged(IntPtr source, IMemoryOwner<byte> destination, int count)
    {
        if (count <= 0) return;

        fixed (byte* dst = destination.Memory.Span)
        {
            Buffer.MemoryCopy(source.ToPointer(), dst, destination.Memory.Length, count);
        }
    }

    public void CopyToBgra(byte[] dst)
    {
        var y = _y.Memory.Span.Slice(0, YSize);
        var u = _u.Memory.Span.Slice(0, USize);
        var v = _v.Memory.Span.Slice(0, VSize);
        PixelConverter.Yuv420ToBgra(
            y, u, v,
            Width, Height,
            StrideY, StrideU, StrideV,
            dst);
    }
}
