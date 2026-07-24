using ComputeSharp.D2D1.WinUI;
using Microsoft.Graphics.Canvas;
using System.Buffers;
using System.Runtime.InteropServices;
using FramePilot.Engine;
using FramePilot.Player.Platforms.Windows.Shaders;
using Windows.Graphics.DirectX;

namespace FramePilot.Player.Platforms.Windows.Frames;

internal sealed class Yuv420pGpuFrame : ICachedFrame
{
    private readonly CanvasBitmap _yBitmap;
    private readonly CanvasBitmap _uBitmap;
    private readonly CanvasBitmap _vBitmap;
    private readonly PixelShaderEffect<Yuv420pToBgraShader> _effect;

    public int Width { get; }
    public int Height { get; }

    public bool IsOnGpu => true;

    internal ICanvasImage Image => _effect;

    public Yuv420pGpuFrame(
        int width,
        int height,
        int stride0,
        IntPtr plane0, int plane0Size,   // Y
        IntPtr plane1, int plane1Size,   // U
        IntPtr plane2, int plane2Size)   // V
    {
        if (width <= 0 || height <= 0)
            throw new ArgumentOutOfRangeException(nameof(width));
        if (plane0 == IntPtr.Zero || plane1 == IntPtr.Zero || plane2 == IntPtr.Zero)
            throw new ArgumentNullException(nameof(plane0), "Plane pointers cannot be null.");

        Width = width;
        Height = height;

        var device = CanvasDevice.GetSharedDevice();

        int halfWidth = width / 2;
        int halfHeight = height / 2;
        if (halfWidth <= 0 || halfHeight <= 0)
            throw new ArgumentException("Invalid size for YUV420p (requires even width/height).");

        // --- Y plane ---

        int strideY = stride0 > 0 ? stride0 : width;
        byte[]? yBytes = null;
        byte[]? uBytes = null;
        byte[]? vBytes = null;
        try
        {
            yBytes = PackPlane(
                plane0,
                strideY,
                width,
                height,
                1,
                plane0Size);

            _yBitmap = CanvasBitmap.CreateFromBytes(
                device,
                yBytes,
                width,
                height,
                DirectXPixelFormat.A8UIntNormalized); // Y in .W

            // --- U plane ---

            // Infer U stride from buffer size if needed
            int strideU = plane1Size / halfHeight;
            if (strideU < halfWidth)
                throw new ArgumentException("U plane too small for YUV420p.", nameof(plane1Size));

            uBytes = PackPlane(
                plane1,
                strideU,
                halfWidth,
                halfHeight,
                1,
                plane1Size);

            _uBitmap = CanvasBitmap.CreateFromBytes(
                device,
                uBytes,
                halfWidth,
                halfHeight,
                DirectXPixelFormat.A8UIntNormalized); // U in .W

            // --- V plane ---

            int strideV = plane2Size / halfHeight;
            if (strideV < halfWidth)
                throw new ArgumentException("V plane too small for YUV420p.", nameof(plane2Size));

            vBytes = PackPlane(
                plane2,
                strideV,
                halfWidth,
                halfHeight,
                1,
                plane2Size);

            _vBitmap = CanvasBitmap.CreateFromBytes(
                device,
                vBytes,
                halfWidth,
                halfHeight,
                DirectXPixelFormat.A8UIntNormalized); // V in .W
        }
        finally
        {
            if (yBytes is not null) ArrayPool<byte>.Shared.Return(yBytes);
            if (uBytes is not null) ArrayPool<byte>.Shared.Return(uBytes);
            if (vBytes is not null) ArrayPool<byte>.Shared.Return(vBytes);
        }

        // --- Shader effect ---

        _effect = new PixelShaderEffect<Yuv420pToBgraShader>();
        _effect.Sources[0] = _yBitmap;
        _effect.Sources[1] = _uBitmap;
        _effect.Sources[2] = _vBitmap;
    }

    public void Dispose()
    {
        _effect.Dispose();
        _yBitmap.Dispose();
        _uBitmap.Dispose();
        _vBitmap.Dispose();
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
            throw new ArgumentException("Plane size too small for given stride/height.");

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
                Marshal.Copy(srcRow, dst, dstIndex, rowSize);
            }
        }

        return dst;
    }
}
