using System.Runtime.InteropServices;
using CoreGraphics;
using Foundation;
using UIKit;
using FramePilot.Engine;
using FramePilot.Player.Internal.Frames;

namespace FramePilot.Player.Platforms.MacCatalyst.Frames;

internal sealed class CoreGraphicsGpuFrame : ICachedFrame
{
    private readonly byte[] _bgra;
    private readonly CGColorSpace _colorSpace = CGColorSpace.CreateDeviceRGB();
    private UIImage? _image;

    public int Width { get; }
    public int Height { get; }
    public bool IsOnGpu => true;

    internal UIImage Image => _image ??= CreateImage();

    public CoreGraphicsGpuFrame(int width, int height, int stride0, IntPtr plane0, int plane0Size)
    {
        Width = width;
        Height = height;
        _bgra = CopyBgra(width, height, stride0, plane0, plane0Size);
    }

    public CoreGraphicsGpuFrame(int width, int height, byte[] bgra)
    {
        Width = width;
        Height = height;
        _bgra = bgra;
    }


    public static CoreGraphicsGpuFrame FromNv12(int width, int height, int yStride, IntPtr yPlane, int ySize, IntPtr uvPlane, int uvSize)
    {
        var yBytes = CopyPlane(width, height, 1, yStride, yPlane, ySize);
        var uvBytes = CopyPlane(width / 2, height / 2, 2, 0, uvPlane, uvSize);
        return FromNv12(width, height, yBytes, uvBytes);
    }

    public static CoreGraphicsGpuFrame FromYuv420p(int width, int height, int yStride, IntPtr yPlane, int ySize, IntPtr uPlane, int uSize, IntPtr vPlane, int vSize)
    {
        var yBytes = CopyPlane(width, height, 1, yStride, yPlane, ySize);
        var uBytes = CopyPlane(width / 2, height / 2, 1, 0, uPlane, uSize);
        var vBytes = CopyPlane(width / 2, height / 2, 1, 0, vPlane, vSize);
        return FromYuv420p(width, height, yBytes, uBytes, vBytes);
    }

    public static CoreGraphicsGpuFrame FromNv12(int width, int height, byte[] yPlane, byte[] uvPlane)
    {
        var bgra = new byte[width * height * 4];
        BgraConversion.Nv12ToBgra(yPlane, uvPlane, width, height, bgra);
        return new CoreGraphicsGpuFrame(width, height, bgra);
    }

    public static CoreGraphicsGpuFrame FromYuv420p(int width, int height, byte[] yPlane, byte[] uPlane, byte[] vPlane)
    {
        var bgra = new byte[width * height * 4];
        BgraConversion.Yuv420pToBgra(yPlane, uPlane, vPlane, width, height, bgra);
        return new CoreGraphicsGpuFrame(width, height, bgra);
    }

    public void CopyToBgra(byte[] dst)
    {
        if (dst.Length < _bgra.Length)
        {
            throw new ArgumentException("Destination buffer too small.", nameof(dst));
        }

        Buffer.BlockCopy(_bgra, 0, dst, 0, _bgra.Length);
    }

    public void Dispose()
    {
        _image?.Dispose();
        _colorSpace.Dispose();
    }

    private UIImage CreateImage()
    {
        using var data = NSData.FromArray(_bgra);
        using var provider = new CGDataProvider(data);
        using var image = new CGImage(
            Width,
            Height,
            8,
            32,
            Width * 4,
            _colorSpace,
            CGBitmapFlags.ByteOrder32Little | CGBitmapFlags.PremultipliedFirst,
            provider,
            null,
            false,
            CGColorRenderingIntent.Default);

        return UIImage.FromImage(image);
    }

    private static byte[] CopyPlane(int width, int height, int bytesPerPixel, int stride, IntPtr plane, int planeSize)
    {
        int rowSize = width * bytesPerPixel;
        int srcStride = stride > 0 ? stride : planeSize / height;
        int needed = rowSize * height;
        if (srcStride < rowSize || planeSize < srcStride * height)
        {
            throw new ArgumentException("Plane buffer is smaller than expected for given stride/height.", nameof(planeSize));
        }

        var dst = new byte[needed];
        if (srcStride == rowSize)
        {
            Marshal.Copy(plane, dst, 0, needed);
        }
        else
        {
            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(plane + y * srcStride, dst, y * rowSize, rowSize);
            }
        }

        return dst;
    }

    private static byte[] CopyBgra(int width, int height, int stride0, IntPtr plane0, int plane0Size)
    {
        int srcStride = stride0 > 0 ? stride0 : width * 4;
        int rowSize = width * 4;
        int needed = rowSize * height;
        if (plane0Size < srcStride * height)
        {
            throw new ArgumentException("Source BGRA buffer is smaller than expected for given stride/height.", nameof(plane0Size));
        }

        var dst = new byte[needed];
        if (srcStride == rowSize)
        {
            Marshal.Copy(plane0, dst, 0, needed);
        }
        else
        {
            for (int y = 0; y < height; y++)
            {
                Marshal.Copy(plane0 + y * srcStride, dst, y * rowSize, rowSize);
            }
        }

        return dst;
    }
}
