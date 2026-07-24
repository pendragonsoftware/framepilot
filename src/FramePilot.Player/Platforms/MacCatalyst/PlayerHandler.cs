using AVFoundation;
using CoreMedia;
using Foundation;
using Microsoft.Maui.Handlers;
using UIKit;
using FramePilot.Player.Internal;

namespace FramePilot.Player.Platforms.MacCatalyst;

internal class AVPlayerHostView : UIView
{
    readonly AVPlayerLayer _layer = (AVPlayerLayer)AVPlayerLayer.Create();
    public AVPlayer? Player
    {
        get => _layer.Player;
        set => _layer.Player = value;
    }

    public AVPlayerHostView()
    {
        Layer.AddSublayer(_layer);
    }

    public override void LayoutSubviews()
    {
        base.LayoutSubviews();
        _layer.Frame = Bounds;
        _layer.VideoGravity = AVLayerVideoGravity.ResizeAspect;
    }
}

internal class PlayerHandler : ViewHandler<Player, AVPlayerHostView>, IFramePilotHandler
{
    public static IPropertyMapper<Player, PlayerHandler> Mapper =
        new PropertyMapper<Player, PlayerHandler>(ViewHandler.ViewMapper)
        {
            [nameof(Player.FilePath)] = MapFilePath,
            [nameof(Player.Volume)] = MapVolume,
            [nameof(Player.PlaybackRate)] = MapPlaybackRate,
        };

    public static CommandMapper<Player, PlayerHandler> CommandMapper =
        new(ViewHandler.ViewCommandMapper)
        {
            [nameof(Player.Play)] = (h, v, a) => h.PlatformPlay(),
            [nameof(Player.Pause)] = (h, v, a) => h.PlatformPause(),
            [nameof(Player.TogglePlayPause)] = (h, v, a) => h.PlatformToggle(),
            [nameof(Player.SeekTo)] = (h, v, a) => h.PlatformSeekTo((TimeSpan)a!),
            [nameof(Player.GetCurrentPosition)] = (h, v, a) => h.PlatformGetCurrent(),
        };

    public PlayerHandler() : base(Mapper, CommandMapper) { }

    private AVPlayerHostView? _hostView;
    private AVPlayer? _player;
    private IDisposable? _rateObserver;
    private NSObject? _timeObserver;

    protected override AVPlayerHostView CreatePlatformView()
    {
        _hostView = new AVPlayerHostView();
        _player = new AVPlayer();
        _hostView.Player = _player;

        // 1) Periodic time updates (~10x/sec)
        var interval = new CMTime(1, 10);
        _timeObserver = _player.AddPeriodicTimeObserver(interval, null, t =>
        {
            var ts = TimeSpan.FromSeconds(t.Seconds);
            VirtualView?.RaisePositionChanged(ts);
        });

        // 2) KVO for "rate" (playing state)
        _rateObserver = _player.AddObserver(
            "rate",
            NSKeyValueObservingOptions.New,
            change =>
            {
                var isPlaying = (_player?.Rate ?? 0) > 0;
                VirtualView?.RaisePlayingChanged(isPlaying);
            });

        return _hostView;
    }

    protected override void DisconnectHandler(AVPlayerHostView platformView)
    {
        if (_timeObserver is not null && _player is not null)
        {
            _player.RemoveTimeObserver(_timeObserver);
            _timeObserver.Dispose();
            _timeObserver = null;
        }
        _rateObserver?.Dispose();
        _rateObserver = null;

        _player?.Pause();
        _player?.Dispose();
        _player = null;
        _hostView = null;
        base.DisconnectHandler(platformView);
    }

    public static void MapFilePath(PlayerHandler h, Player v)
    {
        if (h._player is null || string.IsNullOrWhiteSpace(v.FilePath)) return;

        var url = NSUrl.CreateFileUrl(v.FilePath, null);
        var item = new AVPlayerItem(url);
        h._player.ReplaceCurrentItemWithPlayerItem(item);
    }

    public static void MapVolume(PlayerHandler h, Player v)
    {
        if (h._player is null) return;
        h._player.Volume = (float)Math.Clamp(v.Volume, 0, 1);
    }

    public static void MapPlaybackRate(PlayerHandler h, Player v)
    {
        if (h._player is null) return;

        if (h._player.CurrentItem is not null)
        {
            h._player.CurrentItem.CanPlayFastForward.ToString(); // touch to ensure loaded
        }
        // AVPlayer uses Rate when playing; set on play
        if (h._player.Rate > 0)
            h._player.Rate = (float)Math.Max(0.1, v.PlaybackRate);
    }

    protected void PlatformPlay()
    {
        if (_player is null) return;
        _player.Play();
        _player.Rate = (float)Math.Max(0.1, VirtualView?.PlaybackRate ?? 1.0);
    }

    protected void PlatformPause()
    {
        _player?.Pause();
    }

    protected void PlatformToggle()
    {
        if (_player is null) return;
        if (_player.Rate > 0) _player.Pause(); else PlatformPlay();
    }

    protected void PlatformSeekTo(TimeSpan position)
    {
        if (_player is null) return;

        // precise enough for UI seeking; 600 is a common timescale
        var cm = CMTime.FromSeconds(position.TotalSeconds, 600);

        // simplest:
        _player?.Seek(cm);
    }

    public TimeSpan PlatformGetCurrent()
    {
        if (_player is null) return TimeSpan.Zero;
        var t = _player.CurrentTime;
        return TimeSpan.FromSeconds(t.Seconds);
    }
}