using System.Buffers;
using System.Runtime.InteropServices;
using FramePilot.Engine.Internal.Renderers;

namespace FramePilot.Engine;

internal sealed class Nv12MemoryOwnerFrame : IDisposable, ICachedFrame
{
    private IMemoryOwner<byte> _y = null!;
    private IMemoryOwner<byte> _uv = null!;

    public int Width { get; private set; }
    public int Height { get; private set; }
    public int StrideY { get; private set; }
    public int StrideUV { get; private set; }
    public int YSize { get; private set; }
    public int UVSize { get; private set; }

    public bool IsOnGpu => false;

    public Nv12MemoryOwnerFrame(int width, int height, int stride0,
        IntPtr plane0, int plane0Size, IntPtr plane1, int plane1Size)
    {
        var h2 = Math.Max(1, height / 2);
        var stride1 = plane1Size > 0 ? plane1Size / h2 : 0; // UV stride

        Width = width;
        Height = height;

        _y = MemoryPool<byte>.Shared.Rent(plane0Size);
        CopyFromUnmanaged(plane0, _y, plane0Size);
        StrideY = stride0;
        YSize = plane0Size;

        _uv = MemoryPool<byte>.Shared.Rent(plane1Size);
        CopyFromUnmanaged(plane1, _uv, plane1Size);
        StrideUV = stride1;
        UVSize = plane1Size;
    }

    public Nv12MemoryOwnerFrame(int width, int height, byte[] yPlane, byte[] uvPlane)
    {
        ArgumentNullException.ThrowIfNull(yPlane);
        ArgumentNullException.ThrowIfNull(uvPlane);

        Width = width;
        Height = height;
        StrideY = width;
        StrideUV = width;
        YSize = yPlane.Length;
        UVSize = uvPlane.Length;

        _y = MemoryPool<byte>.Shared.Rent(yPlane.Length);
        yPlane.CopyTo(_y.Memory.Span);

        _uv = MemoryPool<byte>.Shared.Rent(uvPlane.Length);
        uvPlane.CopyTo(_uv.Memory.Span);
    }

    public void Dispose()
    {
        _y?.Dispose();
        _uv?.Dispose();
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
        var uv = _uv.Memory.Span.Slice(0, UVSize);
        PixelConverter.Nv12ToBgra(
            y, uv,
            Width, Height,
            StrideY, StrideUV,
            dst);
    }
}
