using UIKit;
using FramePilot.Engine;
using FramePilot.Player.Platforms.MacCatalyst.Frames;

namespace FramePilot.Player.Platforms.MacCatalyst.Renderers;

internal sealed class CoreGraphicsFrameRenderer(UIImageView imageView) : IFrameRenderer
{
    public void Render(ICachedFrame frame)
    {
        if (frame is not CoreGraphicsGpuFrame gpuFrame)
        {
            throw new ArgumentException("CoreGraphicsFrameRenderer requires a Mac Catalyst GPU frame.", nameof(frame));
        }

        imageView.Image = gpuFrame.Image;
    }

    public void Dispose()
    {
        imageView.Image = null;
    }
}
