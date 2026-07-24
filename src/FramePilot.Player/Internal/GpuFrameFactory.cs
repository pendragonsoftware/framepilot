using System.Runtime.InteropServices;
using FramePilot.Engine;
using FramePilot.Engine.Internal.Frames;
using FramePilot.Player.Internal.Frames;
#if WINDOWS
using FramePilot.Player.Platforms.Windows.Frames;
#endif
#if MACCATALYST
using FramePilot.Player.Platforms.MacCatalyst.Frames;
#endif

namespace FramePilot.Player.Internal;

internal class GpuFrameFactory : FrameFactory, IFrameFactory
{
    public override ICachedFrame Create(
        PixelFormat pixelFormat,
        bool useGpu,
        int width,
        int height,
        int stride0,
        IntPtr plane0, int plane0Size,
        IntPtr plane1, int plane1Size,
        IntPtr plane2, int plane2Size)
    {
        if (useGpu)
        {
#if WINDOWS
            switch (pixelFormat)
            {
                case PixelFormat.BGRA:
                    return new BgraGpuFrame(width, height, stride0, plane0, plane0Size);

                case PixelFormat.YUV420P:
                    return new Yuv420pGpuFrame(width, height, stride0, plane0, plane0Size, plane1, plane1Size, plane2, plane2Size);

                case PixelFormat.NV12:
                    return new Nv12GpuFrame(width, height, stride0, plane0, plane0Size, plane1, plane1Size);
            }
#elif MACCATALYST
            if (OperatingSystem.IsMacCatalyst())
            {
                return pixelFormat switch
                {
                    PixelFormat.BGRA => new CoreGraphicsGpuFrame(width, height, stride0, plane0, plane0Size),
                    PixelFormat.YUV420P => CoreGraphicsGpuFrame.FromYuv420p(width, height, stride0, plane0, plane0Size, plane1, plane1Size, plane2, plane2Size),
                    PixelFormat.NV12 => CoreGraphicsGpuFrame.FromNv12(width, height, stride0, plane0, plane0Size, plane1, plane1Size),
                    _ => base.Create(pixelFormat, useGpu, width, height, stride0, plane0, plane0Size, plane1, plane1Size, plane2, plane2Size)
                };
            }
#endif
        }
        return base.Create(pixelFormat, useGpu, width, height, stride0, plane0, plane0Size, plane1, plane1Size, plane2, plane2Size);
    }

    public override ICachedFrame Create(PixelFormat pixelFormat, bool useGpu, int width, int height, byte[] plane0, byte[] plane1, byte[] plane2)
    {
        if (useGpu)
        {
#if WINDOWS
            switch (pixelFormat)
            {
                case PixelFormat.BGRA:
                    return CreateGpuBgraFrame(plane0, width, height);

                case PixelFormat.YUV420P:
                    return CreateGpuYuv420pFrame(width, height, plane0, plane1, plane2);

                case PixelFormat.NV12:
                    return CreateGpuNv12Frame(width, height, plane0, plane1);
            }
#elif MACCATALYST
            if (OperatingSystem.IsMacCatalyst())
            {
                return pixelFormat switch
                {
                    PixelFormat.BGRA => new CoreGraphicsGpuFrame(width, height, plane0),
                    PixelFormat.YUV420P => CoreGraphicsGpuFrame.FromYuv420p(width, height, plane0, plane1, plane2),
                    PixelFormat.NV12 => CoreGraphicsGpuFrame.FromNv12(width, height, plane0, plane1),
                    _ => throw new Exception("Unknown pixel format")
                };
            }
#endif
        }

        {
            switch (pixelFormat)
            {
                case PixelFormat.BGRA:
                    return new BgraFrame(width, height, plane0);

                case PixelFormat.YUV420P:
                    return new Yuv420pFrame(width, height, plane0, plane1, plane2);

                case PixelFormat.NV12:
                    return new Nv12Frame(width, height, plane0, plane1);
            }
        }

        throw new Exception("Unknown pixel format");
    }

#if WINDOWS
    private static ICachedFrame CreateGpuBgraFrame(byte[] bgraBytes, int width, int height)
    {
        var handle = GCHandle.Alloc(bgraBytes, GCHandleType.Pinned);
        try
        {
            var ptr = handle.AddrOfPinnedObject();
            return new BgraGpuFrame(width, height, width * 4, ptr, bgraBytes.Length);
        }
        finally
        {
            handle.Free();
        }
    }

    private static ICachedFrame CreateGpuNv12Frame(int width, int height, byte[] yPlane, byte[] uvPlane)
    {
        var yHandle = GCHandle.Alloc(yPlane, GCHandleType.Pinned);
        var uvHandle = GCHandle.Alloc(uvPlane, GCHandleType.Pinned);
        try
        {
            return new Nv12GpuFrame(
                width,
                height,
                width,
                yHandle.AddrOfPinnedObject(),
                yPlane.Length,
                uvHandle.AddrOfPinnedObject(),
                uvPlane.Length);
        }
        finally
        {
            yHandle.Free();
            uvHandle.Free();
        }
    }

    private static ICachedFrame CreateGpuYuv420pFrame(int width, int height, byte[] yPlane, byte[] uPlane, byte[] vPlane)
    {
        var yHandle = GCHandle.Alloc(yPlane, GCHandleType.Pinned);
        var uHandle = GCHandle.Alloc(uPlane, GCHandleType.Pinned);
        var vHandle = GCHandle.Alloc(vPlane, GCHandleType.Pinned);
        try
        {
            return new Yuv420pGpuFrame(
                width,
                height,
                width,
                yHandle.AddrOfPinnedObject(),
                yPlane.Length,
                uHandle.AddrOfPinnedObject(),
                uPlane.Length,
                vHandle.AddrOfPinnedObject(),
                vPlane.Length);
        }
        finally
        {
            yHandle.Free();
            uHandle.Free();
            vHandle.Free();
        }
    }
#endif
}
