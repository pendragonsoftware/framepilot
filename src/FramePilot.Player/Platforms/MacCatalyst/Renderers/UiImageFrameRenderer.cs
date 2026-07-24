using CoreGraphics;
using Foundation;
using UIKit;
using FramePilot.Engine;
using FramePilot.Engine.Internal.Renderers;

namespace FramePilot.Player.Platforms.MacCatalyst.Renderers;

internal sealed class UiImageFrameRenderer(UIImageView imageView) : ScratchFrameRenderer, IFrameRenderer
{
    private readonly CGColorSpace _colorSpace = CGColorSpace.CreateDeviceRGB();
    private UIImage? _currentImage;

    public void Render(ICachedFrame frame)
    {
        var scratch = EnsureScratch(frame);
        frame.CopyToBgra(scratch);

        using var data = NSData.FromArray(scratch);
        using var provider = new CGDataProvider(data);
        using var image = new CGImage(
            frame.Width,
            frame.Height,
            8,
            32,
            frame.Width * 4,
            _colorSpace,
            CGBitmapFlags.ByteOrder32Little | CGBitmapFlags.PremultipliedFirst,
            provider,
            null,
            false,
            CGColorRenderingIntent.Default);

        var oldImage = _currentImage;
        _currentImage = UIImage.FromImage(image);
        imageView.Image = _currentImage;
        oldImage?.Dispose();
    }

    public override void Dispose()
    {
        if (ReferenceEquals(imageView.Image, _currentImage))
        {
            imageView.Image = null;
        }

        _currentImage?.Dispose();
        _currentImage = null;
        _colorSpace.Dispose();
        base.Dispose();
    }
}
