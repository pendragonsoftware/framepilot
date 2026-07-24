using ComputeSharp.D2D1.WinUI;
using Microsoft.Graphics.Canvas;
using System.Buffers;
using System.Runtime.InteropServices;
using FramePilot.Engine;
using FramePilot.Player.Platforms.Windows.Shaders;
using Windows.Graphics.DirectX;

namespace FramePilot.Player.Platforms.Windows.Frames;

internal sealed class Nv12GpuFrame : ICachedFrame
{
    private readonly CanvasBitmap _yBitmap;
    private readonly CanvasBitmap _uvBitmap;
    private readonly PixelShaderEffect<Nv12ToBgraShader> _effect;

    public int Width { get; }
    public int Height { get; }

    public bool IsOnGpu => true;

    internal ICanvasImage Image => _effect;

    public Nv12GpuFrame(
        int width,
        int height,
        int yStride,
        IntPtr yPlane, int ySize,
        IntPtr uvPlane, int uvSize)
    {
        Width = width;
        Height = height;

        var device = CanvasDevice.GetSharedDevice();

        byte[]? yBytes = null;
        byte[]? uvBytes = null;
        try
        {
            // 1) Copy planes into tightly packed pooled buffers (no colorspace math yet)
            // Y -> 8bpp
            yBytes = PackPlane(yPlane, yStride, width, height, 1, ySize);

            int halfHeight = height / 2;
            var uvStride = uvSize / halfHeight;

            // UV -> 8+8 interleaved, half res
            int chromaWidth = width / 2;
            int chromaHeight = height / 2;
            uvBytes = PackPlane(uvPlane, uvStride, chromaWidth, chromaHeight, 2, uvSize);

            // 2) Create Win2D bitmaps for the planes
            _yBitmap = CanvasBitmap.CreateFromBytes(
                device,
                yBytes,
                width,
                height,
                DirectXPixelFormat.A8UIntNormalized);          // maps to R8 for D2D

            _uvBitmap = CanvasBitmap.CreateFromBytes(
                device,
                uvBytes,
                chromaWidth,
                chromaHeight,
                DirectXPixelFormat.R8G8UIntNormalized);        // U/V interleaved
        }
        finally
        {
            if (yBytes is not null) ArrayPool<byte>.Shared.Return(yBytes);
            if (uvBytes is not null) ArrayPool<byte>.Shared.Return(uvBytes);
        }

        _effect = new PixelShaderEffect<Nv12ToBgraShader>();
        _effect.Sources[0] = _yBitmap;
        _effect.Sources[1] = _uvBitmap;
    }

    public void Dispose()
    {
        _effect.Dispose();
        _yBitmap.Dispose();
        _uvBitmap.Dispose();
    }

    public void CopyToBgra(byte[] dst)
    {
        if (dst is null)
            throw new ArgumentNullException(nameof(dst));

        int needed = Width * Height * 4;
        if (dst.Length < needed)
            throw new ArgumentException("Destination buffer too small.", nameof(dst));

        var device = CanvasDevice.GetSharedDevice();

        using var target = new CanvasRenderTarget(device, Width, Height, 96);
        using (var ds = target.CreateDrawingSession())
        {
            ds.DrawImage(_effect);
        }

        var pixels = target.GetPixelBytes();
        Buffer.BlockCopy(pixels, 0, dst, 0, needed);
    }

    private static byte[] PackPlane(
       IntPtr src,
       int srcStride,
       int width,
       int height,
       int bytesPerPixel,
       int srcSize)
    {
        int rowSize = width * bytesPerPixel;
        int needed = rowSize * height;
        if (srcSize < srcStride * height)
            throw new ArgumentException("Plane size too small for given stride/height");

        var dst = ArrayPool<byte>.Shared.Rent(needed);

        if (srcStride == rowSize)
        {
            Marshal.Copy(src, dst, 0, needed);
        }
        else
        {
            for (int y = 0; y < height; y++)
            {
                IntPtr srcRow = src + y * srcStride;
                int dstIndex = y * rowSize;
                Marshal.Copy(srcRow, startIndex: dstIndex, destination: dst, length: rowSize);
            }
        }

        return dst;
    }
}
