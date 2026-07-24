using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using FramePilot.Engine;
using FramePilot.Player.Platforms.Windows.Frames;
using Rect = Windows.Foundation.Rect;

namespace FramePilot.Player.Platforms.Windows.Renderers;

internal sealed class CanvasControlRenderer : IFrameRenderer
{
    private readonly CanvasControl _canvasControl;
    private ICachedFrame? _frame;
    private Aspect _aspect = Aspect.AspectFit;

    public CanvasControlRenderer(CanvasControl canvas)
    {
        _canvasControl = canvas;
        _canvasControl.Draw += OnDraw;
    }

    public void Dispose()
    {
        _canvasControl.Draw -= OnDraw;
    }

    public void Render(ICachedFrame frame)
    {
        _frame = frame;
        _canvasControl.Invalidate();
    }

    public void SetAspect(Aspect aspect)
    {
        _aspect = aspect;
    }

    private void OnDraw(CanvasControl sender, CanvasDrawEventArgs args)
    {
        if (_frame is null)
            return;

        var bitmap = GetBitmap(_frame);
        if (bitmap is null)
            throw new Exception("No bitmap implementation for frame type");

        double frameWidth = _frame.Width;
        double frameHeight = _frame.Height;

        if (frameWidth <= 0 || frameHeight <= 0)
            return;

        double canvasWidth = sender.ActualWidth;
        double canvasHeight = sender.ActualHeight;

        if (canvasWidth <= 0 || canvasHeight <= 0)
            return;

        Rect destRect = _aspect switch
        {
            Aspect.Fill => new Rect(0, 0, canvasWidth, canvasHeight),
            Aspect.AspectFill => CreateAspectRect(frameWidth, frameHeight, canvasWidth, canvasHeight, fit: false),
            _ => CreateAspectRect(frameWidth, frameHeight, canvasWidth, canvasHeight, fit: true)
        };
        var srcRect = new Rect(0, 0, _frame.Width, _frame.Height);

        try
        {
            args.DrawingSession.DrawImage(bitmap, destRect, srcRect);
        }
        catch
        {
            // Sometimes can be disposed already
        }
    }


    private static Rect CreateAspectRect(double frameWidth, double frameHeight, double canvasWidth, double canvasHeight, bool fit)
    {
        double scale = fit
            ? Math.Min(canvasWidth / frameWidth, canvasHeight / frameHeight)
            : Math.Max(canvasWidth / frameWidth, canvasHeight / frameHeight);

        double drawWidth = frameWidth * scale;
        double drawHeight = frameHeight * scale;

        double offsetX = (canvasWidth - drawWidth) * 0.5;
        double offsetY = (canvasHeight - drawHeight) * 0.5;

        return new Rect(offsetX, offsetY, drawWidth, drawHeight);
    }

    private static ICanvasImage? GetBitmap(ICachedFrame frame) =>
        frame switch
        {
            BgraGpuFrame b => b.Image,
            Nv12GpuFrame n => n.Image,
            Yuv420pGpuFrame y => y.Image,
            _ => null
        };
}