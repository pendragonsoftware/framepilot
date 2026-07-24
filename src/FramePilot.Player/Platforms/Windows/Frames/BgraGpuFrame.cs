using Microsoft.Graphics.Canvas;
using System.Buffers;
using System.Runtime.InteropServices;
using FramePilot.Engine;
using Windows.Graphics.DirectX;

namespace FramePilot.Player.Platforms.Windows.Frames;

internal sealed class BgraGpuFrame : ICachedFrame
{
    private readonly CanvasBitmap _bitmap;

    public int Width { get; }
    public int Height { get; }

    public int Stride => Width * 4;
    public int DataSize => Width * Height * 4;

    public bool IsOnGpu => true;

    internal ICanvasImage Image => _bitmap;

    public BgraGpuFrame(int width, int height, int stride0, IntPtr plane0, int plane0Size)
    {
        Width = width;
        Height = height;

        int srcStride = stride0 > 0 ? stride0 : width * 4;
        int rowSize = width * 4;
        int needed = rowSize * height;

        if (plane0Size < srcStride * height)
        {
            throw new ArgumentException("Source BGRA buffer is smaller than expected for given stride/height.", nameof(plane0Size));
        }

        var buffer = ArrayPool<byte>.Shared.Rent(needed);

        try
        {
            if (srcStride == rowSize)
            {
                // tightly packed, one copy
                Marshal.Copy(plane0, buffer, 0, needed);
            }
            else
            {
                // repack row by row
                for (int y = 0; y < height; y++)
                {
                    IntPtr srcRow = plane0 + y * srcStride;
                    int dstIndex = y * rowSize;
                    Marshal.Copy(srcRow, buffer, dstIndex, rowSize);
                }
            }

            var device = CanvasDevice.GetSharedDevice();
            _bitmap = CanvasBitmap.CreateFromBytes(
                device,
                buffer,
                width,
                height,
                DirectXPixelFormat.B8G8R8A8UIntNormalized);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public void Dispose()
    {
        _bitmap.Dispose();
    }

    public void CopyToBgra(byte[] dst)
    {
        if (dst.Length < DataSize)
            throw new ArgumentException("Destination buffer is too small.", nameof(dst));

        // Readback from GPU into BGRA buffer.
        // CanvasBitmap.GetPixelBytes returns BGRA8 when created as such.
        var pixels = _bitmap.GetPixelBytes();
        Buffer.BlockCopy(pixels, 0, dst, 0, DataSize);
    }
}