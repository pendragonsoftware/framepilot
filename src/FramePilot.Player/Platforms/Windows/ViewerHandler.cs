using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.Maui.Handlers;
using Microsoft.UI.Xaml.Media.Imaging;
using FramePilot.Engine;
using FramePilot.Player.Platforms.Windows.Audio;
using FramePilot.Player.Platforms.Windows.Renderers;
using Grid = Microsoft.UI.Xaml.Controls.Grid;
using Image = Microsoft.UI.Xaml.Controls.Image;

namespace FramePilot.Player.Platforms.Windows;

internal class ViewerHandler() : ViewHandler<Viewer, Grid>(Mapper, CommandMapper)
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

    private Grid? _cpuGrid;
    private Image? _image;
    private WriteableBitmap? _wbmp;     // target we write frames into
    private WriteableBitmapRenderer? _wbmpRenderer;
    private int _srcW, _srcH;
    private bool _subscribed;

    private Grid? _gpuGrid;
    private CanvasControl? _canvasControl;
    private CanvasControlRenderer? _computeShaderPanelRenderer;

    private WasapiAudioOutput? _audioOutput;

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

    protected override Grid CreatePlatformView()
    {
        var root = new Grid();

        _cpuGrid = new Grid();
        _image = new Image { Stretch = Microsoft.UI.Xaml.Media.Stretch.Uniform, IsHitTestVisible = false };
        _cpuGrid.Children.Add(_image);
        root.Children.Add(_cpuGrid);

        _gpuGrid = new Grid();
        _canvasControl = new CanvasControl()
        {
            HorizontalAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Stretch,
            VerticalAlignment = Microsoft.UI.Xaml.VerticalAlignment.Stretch
        };
        _gpuGrid.Children.Add(_canvasControl);
        root.Children.Add(_gpuGrid);

        return root;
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
        Application.Current!.Dispatcher.Dispatch(() =>
        {
            InitForVideo(e);
        });
    }

    private void Eng_OnAudioReady(object? sender, (int FrameIndex, AudioChunk Audio) e)
    {
        _audioOutput?.Submit(e.Audio);
    }

    private void InitForVideo(VideoInformation videoInfo)
    {
        _srcW = videoInfo.Width;
        _srcH = videoInfo.Height;

        _wbmp = new WriteableBitmap(_srcW, _srcH);
        _wbmpRenderer = new WriteableBitmapRenderer(_wbmp);
        _image!.Source = _wbmp;

        _computeShaderPanelRenderer = new CanvasControlRenderer(_canvasControl!);

        if (VirtualView.Engine?.HasAudio == true)
        {
            _audioOutput ??= new WasapiAudioOutput();
        }
    }

    private void Detach()
    {
        var eng = VirtualView?.Engine;
        if (eng == null || !_subscribed) return;

        eng.OnVideoOpened -= Eng_OnVideoOpened;
        eng.OnAudioReady -= Eng_OnAudioReady;
        eng.OnPlaybackFrameAdvanced -= Eng_OnPlaybackFrameAdvanced;
        eng.OnPlaybackStopped -= Eng_OnPlaybackStopped;
        eng.ExitPlayMode();
        _subscribed = false;

        // Optional: release bitmap/source references so GC can reclaim
        if (_image != null) _image.Source = null;
        _wbmpRenderer?.Dispose();
        _wbmp = null;

        _computeShaderPanelRenderer?.Dispose();

        _audioOutput?.Dispose();
        _audioOutput = null;
    }

    public void SetFrameIndex(int frameIndex)
    {
        var eng = VirtualView.Engine;
        if (eng == null || _gpuGrid == null || _cpuGrid == null || _wbmpRenderer == null || _computeShaderPanelRenderer == null)
            return;

        if (eng.IsFrameGpu(frameIndex))
        {
            _gpuGrid.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
            _cpuGrid.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
            eng.RenderFrame(frameIndex, _computeShaderPanelRenderer);
        }
        else
        {
            _gpuGrid.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
            _cpuGrid.Visibility = Microsoft.UI.Xaml.Visibility.Visible;
            eng.RenderFrame(frameIndex, _wbmpRenderer);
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
        // Fires from the playback loop's background thread - marshal to the UI thread the same
        // way Eng_OnVideoOpened already does before touching platform view state.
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

    protected override void DisconnectHandler(Grid platformView)
    {
        Detach();
        base.DisconnectHandler(platformView);
    }
}
