using Microsoft.UI.Xaml.Media.Imaging;
using System.Runtime.InteropServices.WindowsRuntime;
using FramePilot.Engine;
using FramePilot.Engine.Internal.Renderers;

namespace FramePilot.Player.Platforms.Windows.Renderers;

internal sealed class WriteableBitmapRenderer(WriteableBitmap wbmp) : ScratchFrameRenderer, IFrameRenderer
{
    private Stream _wbmpStream = wbmp.PixelBuffer.AsStream(); // cached stream wrapper

    public override void Dispose()
    {
        _wbmpStream.Dispose();
        base.Dispose();
    }

    public void Render(ICachedFrame frame)
    {
        var scratch = EnsureScratch(frame);

        frame.CopyToBgra(scratch);

        _wbmpStream.Seek(0, SeekOrigin.Begin);
        _wbmpStream.Write(scratch, 0, scratch.Length);

        wbmp.Invalidate();
    }
}