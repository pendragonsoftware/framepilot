using CoreGraphics;
using Microsoft.Maui.Handlers;
using UIKit;
using FramePilot.Engine;
using FramePilot.Player.Platforms.MacCatalyst.Audio;
using FramePilot.Player.Platforms.MacCatalyst.Renderers;

namespace FramePilot.Player.Platforms.MacCatalyst;

internal class ViewerHandler : ViewHandler<Viewer, UIView>
{
    public static IPropertyMapper<Viewer, ViewerHandler> Mapper =
        new PropertyMapper<Viewer, ViewerHandler>(ViewHandler.ViewMapper)
        {
            [nameof(Viewer.Engine)] = MapEngine,
            [nameof(Viewer.PlaybackRate)] = MapPlaybackRate
        };
    public static CommandMapper<Viewer, ViewerHandler> CommandMapper =
        new(ViewHandler.ViewCommandMapper)
        {
            [nameof(Viewer.SetFrameIndex)] = MapSetFrame,
            [nameof(Viewer.Play)] = (h, v, a) => h.PlatformPlay(reverse: false),
            [nameof(Viewer.ReversePlay)] = (h, v, a) => h.PlatformPlay(reverse: true),
            [nameof(Viewer.Pause)] = (h, v, a) => h.PlatformPause(),
        };

    public ViewerHandler() : base(Mapper, CommandMapper) { }

    private bool _subscribed;
    private UIImageView? _imageView;
    private UiImageFrameRenderer? _cpuRenderer;
    private CoreGraphicsFrameRenderer? _gpuRenderer;
    private AvAudioEngineOutput? _audioOutput;

    private static void MapEngine(ViewerHandler h, Viewer v)
    {
        h.Detach();
        h.Attach();
        MapPlaybackRate(h, v);
    }

    private static void MapPlaybackRate(ViewerHandler h, Viewer v)
    {
        if (v.Engine is not null)
        {
            v.Engine.PlaybackRate = v.PlaybackRate;
        }
        h._audioOutput?.Reset();
    }

    public static void MapSetFrame(ViewerHandler handler, Viewer viewer, object? args)
    {
        if (args is int index)
        {
            handler.SetFrameIndex(index);
        }
    }

    protected override UIView CreatePlatformView()
    {
        var root = new UIView { BackgroundColor = UIColor.Black };
        _imageView = new UIImageView { ContentMode = UIViewContentMode.ScaleAspectFit };
        root.AddSubview(_imageView);
        return root;
    }

    public override void PlatformArrange(Microsoft.Maui.Graphics.Rect rect)
    {
        base.PlatformArrange(rect);
        var frame = new CGRect(0, 0, rect.Width, rect.Height);
        _imageView!.Frame = frame;
    }

    private void Attach()
    {
        var eng = VirtualView.Engine;
        if (eng == null || _subscribed) return;

        if (eng.IsOpen)
        {
            InitForVideo(eng.VideoInfo!);
        }

        eng.OnVideoOpened += Eng_OnVideoOpened;
        eng.OnAudioReady += Eng_OnAudioReady;
        eng.OnPlaybackStopped += Eng_OnPlaybackStopped;

        _subscribed = true;
    }

    private void Eng_OnVideoOpened(object? sender, VideoInformation e)
    {
        Application.Current!.Dispatcher.Dispatch(() => InitForVideo(e));
    }

    private void Eng_OnAudioReady(object? sender, (int FrameIndex, AudioChunk Audio) e)
    {
        _audioOutput?.Submit(e.Audio);
    }

    private void InitForVideo(VideoInformation videoInfo)
    {
        _cpuRenderer?.Dispose();
        _gpuRenderer?.Dispose();
        _cpuRenderer = new UiImageFrameRenderer(_imageView!);
        _gpuRenderer = new CoreGraphicsFrameRenderer(_imageView!);

        if (videoInfo.HasAudio)
        {
            _audioOutput ??= new AvAudioEngineOutput();
        }
    }

    private void Detach()
    {
        var eng = VirtualView.Engine;
        if (eng == null || !_subscribed) return;
        _imageView!.Image = null;

        eng.OnVideoOpened -= Eng_OnVideoOpened;
        eng.OnAudioReady -= Eng_OnAudioReady;
        eng.OnPlaybackFrameAdvanced -= Eng_OnPlaybackFrameAdvanced;
        eng.OnPlaybackStopped -= Eng_OnPlaybackStopped;
        eng.ExitPlayMode();
        _cpuRenderer?.Dispose();
        _cpuRenderer = null;
        _gpuRenderer?.Dispose();
        _gpuRenderer = null;
        _audioOutput?.Dispose();
        _audioOutput = null;

        _subscribed = false;
    }

    private void SetFrameIndex(int frameIndex)
    {
        var eng = VirtualView.Engine;
        if (eng == null) return;

        if (eng.IsFrameGpu(frameIndex))
        {
            if (_gpuRenderer is not null)
            {
                eng.RenderFrame(frameIndex, _gpuRenderer);
            }
        }
        else if (_cpuRenderer is not null)
        {
            eng.RenderFrame(frameIndex, _cpuRenderer);
        }

        if (!eng.IsPlaying)
        {
            _audioOutput?.Reset();
        }
    }

    private void PlatformPlay(bool reverse)
    {
        var eng = VirtualView.Engine;
        if (eng == null) return;

        _audioOutput?.Reset();
        eng.OnPlaybackFrameAdvanced -= Eng_OnPlaybackFrameAdvanced;
        eng.OnPlaybackFrameAdvanced += Eng_OnPlaybackFrameAdvanced;
        if (reverse)
        {
            eng.EnterReversePlayMode();
        }
        else
        {
            eng.EnterPlayMode();
        }
    }

    private void PlatformPause()
    {
        var eng = VirtualView?.Engine;
        if (eng == null) return;

        eng.ExitPlayMode();
        eng.OnPlaybackFrameAdvanced -= Eng_OnPlaybackFrameAdvanced;
        _audioOutput?.Reset();
    }

    private void Eng_OnPlaybackFrameAdvanced(object? sender, int frameIndex)
    {
        Application.Current!.Dispatcher.Dispatch(() => SetFrameIndex(frameIndex));
    }

    private void Eng_OnPlaybackStopped(object? sender, EventArgs e)
    {
        if (sender is IVideoEngineManager eng)
        {
            eng.OnPlaybackFrameAdvanced -= Eng_OnPlaybackFrameAdvanced;
        }
        _audioOutput?.Reset();
    }

    protected override void DisconnectHandler(UIView platformView)
    {
        Detach();
        base.DisconnectHandler(platformView);
    }
}