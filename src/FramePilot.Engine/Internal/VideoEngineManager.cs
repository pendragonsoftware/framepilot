using System.Collections.Concurrent;
using System.Threading;
using System.Diagnostics;
using FramePilot.Engine.Internal.Frames;

namespace FramePilot.Engine.Internal;

internal class VideoEngineManager : IVideoEngineManager
{
    public event EventHandler<int>? OnFrameCached;
    public event EventHandler<int[]>? OnFramesUncached;
    public event EventHandler<VideoInformation>? OnVideoOpened;
    public event EventHandler? OnCacheBudgetApplied;
    public event EventHandler<(int FrameIndex, AudioChunk Audio)>? OnAudioReady;
    public event EventHandler<int>? OnPlaybackFrameAdvanced;
    public event EventHandler? OnPlaybackStopped;

    private readonly IVideoEngineFactory _engineFactory;
    private IVideoEngine? _keyframes;
    private readonly IVideoEngine _forwards;
    private IVideoEngine _backwards;
    private readonly IVideoEngine? _audio;
    private bool _disposeKeyFramesAfterLoad = false;

    private readonly PixelFormat _pixelFormat = PixelFormat.BGRA;

    // Pre-open fallback window/radius - matches the engine's historical defaults so behavior
    // is unchanged until a video is opened and we can convert the MB budget using real dimensions.
    private const int DefaultFrameWindow = 1;
    private const int DefaultKeyFrameRadius = 8;

    // A frameWindow of 0 inverts the bounding range computed in UpdateKeyframesAndTrim (start/end
    // cross after the +1/-1 adjustment below), producing a negative count passed to
    // RequestFrameRange. Never let the computed window go below 1.
    private const int MinFrameWindow = 1;

    private volatile int _frameWindow = DefaultFrameWindow;
    private volatile int _keyFrameRadius = DefaultKeyFrameRadius;
    private volatile int _requestedRamCacheBudgetMb;
    private volatile int _requestedGpuCacheBudgetMb;
    private readonly KeyFrameList _keyFrameList = new();
    private readonly KeyFrameCache _cache = new();
    private CancellationTokenSource? _uncachedRequestCts;
    private int _uncachedRequestedFrameIndex = -1;
    private readonly object _uncachedRequestLock = new();
    private volatile bool _cachingEnabled;

    private int _frameCount = 0;
    private int _lastFrameIndex = -1;
    private int _lastKeyFrameIndex = -1;
    private enum SeekDirection { FORWARDS, BACKWARDS };

    public VideoInformation? VideoInfo { get; private set; }
    public bool IsOpen { get; private set; }
    public bool IsGpuMode { get; }

    public bool CachingEnabled
    {
        get => _cachingEnabled;
        set
        {
            if (_cachingEnabled == value)
            {
                return;
            }

            _cachingEnabled = value;
            if (!value)
            {
                CancelUncachedRequest();
                _forwards.CancelPendingRequests();
                _backwards.CancelPendingRequests();
                _keyframes?.CancelPendingRequests();
                _cache.Clear();
                _lastKeyFrameIndex = -1;
            }
            else if (IsOpen && _lastFrameIndex >= 0)
            {
                PopulateCacheInternal(_lastFrameIndex, false, CancellationToken.None);
            }
        }
    }

    public bool HasAudio => _audio is not null && (VideoInfo?.HasAudio ?? false);
    public bool IsPlaying { get; private set; }

    private double _playbackRate = 1.0;
    public double PlaybackRate
    {
        get => _playbackRate;
        set
        {
            var rate = double.IsFinite(value) && value > 0 ? Math.Clamp(value, 0.1, 4.0) : 1.0;
            _playbackRate = rate;
            _forwards.SetPlaybackRate(rate);
            _backwards.SetPlaybackRate(rate);
            _audio?.SetPlaybackRate(rate);
        }
    }

    // Playback (see EnterPlayMode/ExitPlayMode)
    private const int PlaybackLookaheadSeconds = 2;
    private CancellationTokenSource? _playbackCts;
    private int _playbackFrameIndex;
    private int _playbackReadAheadEnd;
    private int _playbackReadAheadStart;
    private SeekDirection _playbackDirection = SeekDirection.FORWARDS;
    private readonly ConcurrentDictionary<int, byte> _reverseAudioFrames = new();

    public int RequestedCacheBudgetMb => IsGpuMode ? _requestedGpuCacheBudgetMb : _requestedRamCacheBudgetMb;
    public int RequestedRamCacheBudgetMb => _requestedRamCacheBudgetMb;
    public int RequestedGpuCacheBudgetMb => _requestedGpuCacheBudgetMb;
    public int CachedFrameCount => _cache.Count;

    public int EffectiveCacheBudgetMb
    {
        get
        {
            if (!CachingEnabled) return 0;
            if (VideoInfo is null || _keyFrameList.Length <= 0) return RequestedCacheBudgetMb;

            var bytesPerFrame = BytesPerFrame(_pixelFormat, VideoInfo.Width, VideoInfo.Height);
            var avgGop = Math.Max(1.0, (double)_frameCount / Math.Max(1, _keyFrameList.Length));
            var estimatedFrames = (_keyFrameRadius * 2 + 1) + (_frameWindow * 2 * avgGop);
            return (int)(estimatedFrames * bytesPerFrame / (1024.0 * 1024.0));
        }
    }

    public VideoEngineManager(
        IVideoEngineFactory engineFactory,
        PixelFormat pixelFormat,
        bool useGpu,
        int initialRamCacheBudgetMb,
        int initialGpuCacheBudgetMb,
        bool enableAudio,
        bool cachingEnabled)
    {
        _engineFactory = engineFactory;

        _pixelFormat = pixelFormat;
        IsGpuMode = useGpu;
        _requestedRamCacheBudgetMb = Math.Max(0, initialRamCacheBudgetMb);
        _requestedGpuCacheBudgetMb = Math.Max(0, initialGpuCacheBudgetMb);
        _cachingEnabled = cachingEnabled;

        _keyframes = _engineFactory.Create(pixelFormat, false, true, enableAudio: false);
        _forwards = _engineFactory.Create(pixelFormat, false, true, enableAudio: false);
        _backwards = _engineFactory.Create(pixelFormat, false, true, enableAudio: false);
        _audio = enableAudio
            ? _engineFactory.Create(pixelFormat, false, true, enableAudio: true)
            : null;

        _keyframes.OnFrameReady += KeyframeFrameReady;
        _forwards.OnFrameReady += ForwardsFrameReady;
        _backwards.OnFrameReady += BackwardsFrameReady;
        if (_audio is not null)
        {
            _audio.OnAudioReady += AudioReady;
        }


        ApplyCacheBudgetMb(RequestedCacheBudgetMb);
    }

    private static long BytesPerFrame(PixelFormat format, int width, int height)
    {
        var pixels = (long)width * height;
        return format == PixelFormat.BGRA ? pixels * 4 : (pixels * 3) / 2; // YUV420P/NV12 ~= 1.5 bytes/px
    }

    private (int Window, int Radius) ComputeWindowFromBudget(int budgetMb)
    {
        if (VideoInfo is null || _keyFrameList.Length <= 0)
        {
            return (DefaultFrameWindow, DefaultKeyFrameRadius);
        }

        var bytesPerFrame = BytesPerFrame(_pixelFormat, VideoInfo.Width, VideoInfo.Height);
        if (bytesPerFrame <= 0)
        {
            return (DefaultFrameWindow, DefaultKeyFrameRadius);
        }

        var budgetFrames = ((long)Math.Max(0, budgetMb) * 1024L * 1024L) / bytesPerFrame;
        var keyFrameCount = Math.Max(1, _keyFrameList.Length);
        var avgGop = Math.Max(1.0, (double)_frameCount / keyFrameCount);

        // Reserve up to ~20% of the budget (capped at today's default radius) for the sparse
        // "cheap fallback" keyframe radius; spend the remainder on the dense forward/backward window.
        var maxRadiusFrames = DefaultKeyFrameRadius * 2 + 1;
        var reservedForRadius = Math.Min(maxRadiusFrames, Math.Max(0, budgetFrames / 5));
        var radius = (int)(reservedForRadius / 2);

        var remainingFrames = Math.Max(0, budgetFrames - reservedForRadius);
        var window = (int)(remainingFrames / (2 * avgGop));

        window = Math.Clamp(window, MinFrameWindow, Math.Max(MinFrameWindow, keyFrameCount - 1));
        radius = Math.Clamp(radius, 0, Math.Max(0, keyFrameCount - 1));
        return (window, radius);
    }

    public void SetCacheBudgetMb(int megabytes)
    {
        if (IsGpuMode)
        {
            SetGpuCacheBudgetMb(megabytes);
        }
        else
        {
            SetRamCacheBudgetMb(megabytes);
        }
    }

    public void SetRamCacheBudgetMb(int megabytes)
    {
        _requestedRamCacheBudgetMb = Math.Max(0, megabytes);

        if (!IsGpuMode)
        {
            ApplyCacheBudgetMb(_requestedRamCacheBudgetMb);
        }
        else
        {
            OnCacheBudgetApplied?.Invoke(this, EventArgs.Empty);
        }
    }

    public void SetGpuCacheBudgetMb(int megabytes)
    {
        _requestedGpuCacheBudgetMb = Math.Max(0, megabytes);

        if (IsGpuMode)
        {
            ApplyCacheBudgetMb(_requestedGpuCacheBudgetMb);
        }
        else
        {
            OnCacheBudgetApplied?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ApplyCacheBudgetMb(int megabytes)
    {
        var requestedCacheBudgetMb = Math.Max(0, megabytes);

        var (window, radius) = ComputeWindowFromBudget(requestedCacheBudgetMb);
        _frameWindow = window;
        _keyFrameRadius = radius;

        OnCacheBudgetApplied?.Invoke(this, EventArgs.Empty);

        if (CachingEnabled && IsOpen && _lastKeyFrameIndex >= 0)
        {
            var anchorKeyFrameIndex = _lastKeyFrameIndex;
            _ = Task.Run(() => UpdateKeyframesAndTrim(anchorKeyFrameIndex, CancellationToken.None));
        }
    }

    public void Dispose()
    {
        ExitPlayMode();
        CancelUncachedRequest();

        if (_keyframes != null)
        {
            _keyframes.OnFrameReady -= KeyframeFrameReady;
        }
        _forwards.OnFrameReady -= ForwardsFrameReady;
        _backwards.OnFrameReady -= BackwardsFrameReady;
        if (_audio is not null)
        {
            _audio.OnAudioReady -= AudioReady;
        }

        _keyframes?.Dispose();
        _forwards.Dispose();
        _backwards.Dispose();
        _audio?.Dispose();
    }

    public async Task Open(string path, CancellationToken cancellationToken = default)
    {
        //ReverseVideo(path);
        if (_keyframes == null)
        {
            _keyframes = _engineFactory.Create(_pixelFormat, false, true, enableAudio: false);
            _keyframes.OnFrameReady += KeyframeFrameReady;
        }

        // Full open on primary (get metadata), fast open on secondarys
        VideoInfo = await _keyframes.OpenAndRetrieveMetadata(path, cancellationToken);
        _frameCount = VideoInfo.FrameCount;
        _keyFrameList.Set(_keyframes.KeyFrameIndices);
        // Re-derive frameWindow/keyFrameRadius from the requested MB budget now that we know the
        // video's real dimensions. IsOpen is still false here, so this won't also trigger a trim.
        ApplyCacheBudgetMb(RequestedCacheBudgetMb);
        _disposeKeyFramesAfterLoad = _keyframes.KeyFrameIndices.Length <= _keyFrameRadius * 2;
        await _forwards.Open(path, cancellationToken);
        await _backwards.Open(path, cancellationToken);
        if (HasAudio)
        {
            await _audio!.Open(path, cancellationToken);
        }

        IsOpen = true;

        OnVideoOpened?.Invoke(this, VideoInfo);

        if (CachingEnabled)
        {
            _ = Task.Run(() =>
            {
                PopulateCacheInternal(0, false, cancellationToken);
            });
        }
    }

    public void Close()
    {
        ExitPlayMode();

        IsOpen = false;

        _keyframes?.Close();
        _forwards.Close();
        _backwards.Close();
        _audio?.Close();

        _cache.Clear();
        CancelUncachedRequest();
    }

    public bool IsFrameGpu(int frameIndex)
    {
        var frame = _cache.Get(frameIndex);
        return frame.IsOnGpu;
    }

    public void RenderFrame(int frameIndex, IFrameRenderer renderer)
    {
        var frame = _cache.Get(frameIndex);
        renderer.Render(frame);
    }

    public void PopulateCache(int frameIndex, CancellationToken cancellationToken = default)
    {
        PopulateCacheInternal(frameIndex, true, cancellationToken);
    }

    private void PopulateCacheInternal(int frameIndex, bool applyDirection, CancellationToken cancellationToken = default)
    {
        if (!CachingEnabled)
        {
            RequestUncachedFrame(frameIndex, cancellationToken);
            return;
        }

        if (_lastFrameIndex == frameIndex)
            return;

        _ = Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            var direction = frameIndex - _lastFrameIndex > 0 ? SeekDirection.FORWARDS : SeekDirection.BACKWARDS;
            _lastFrameIndex = frameIndex;

            // "Sound for this frame" - the audio a consumer plays for a single-step forward.
            // Requested independently of the keyframe/cache work below, which is skipped when the
            // step doesn't cross a keyframe boundary, so forward single-frame moves have audible
            // feedback even when they stay inside the same GOP.
            if (HasAudio)
            {
                if (direction == SeekDirection.BACKWARDS)
                {
                    _reverseAudioFrames[frameIndex] = 0;
                }
                _audio!.RequestAudioRange(frameIndex, 1, cancellationToken);
            }

            var isKeyFrame = _keyFrameList.GetKeyFrameForFrameIndex(frameIndex, out var keyFrameIndex);
            if (applyDirection)
            {
                if (direction == SeekDirection.FORWARDS && keyFrameIndex < _keyFrameList.Length - 1) keyFrameIndex++;
            }

            if (_lastKeyFrameIndex == keyFrameIndex)
                return;
            _lastKeyFrameIndex = keyFrameIndex;

            var isCached = _cache.TryGet(frameIndex, out var frame);

            UpdateKeyframesAndTrim(keyFrameIndex, cancellationToken);
        });
    }

    // Requests any missing keyframes within radius, requests the dense forward/backward frame
    // window, and evicts anything now outside those bounds. Shared by seeks (PopulateCacheInternal)
    // and live cache-budget changes (SetCacheBudgetMb) so both apply/trim identically.
    private void UpdateKeyframesAndTrim(int keyFrameIndex, CancellationToken cancellationToken)
    {
        if (!CachingEnabled)
        {
            return;
        }
        if (_keyframes != null)
        {
            var keyFrameIndicies = _keyFrameList.GetKeyFramesInRadius(keyFrameIndex, _keyFrameRadius);
            var uncachedKeyFrameIndices = _cache.FilterOutAlreadyCached(keyFrameIndicies);
            if (uncachedKeyFrameIndices.Length > 0)
            {
                _keyframes.RequestKeyFrameSet(uncachedKeyFrameIndices, cancellationToken);
            }
        }

        var (start, middle, end) = _keyFrameList.GetBoundingKeyFrameIndices(keyFrameIndex, _frameWindow);
        if (start == 0 && middle == 0)
        {
            middle = end;
            end = _keyFrameList.Get(Math.Min(_frameWindow * 2, _keyFrameList.Length - 1));
        }
        else if (end == _keyFrameList.Get(_keyFrameList.Length - 1)
                && middle == _keyFrameList.Get(_keyFrameList.Length - 1))
        {
            middle = start;
            start = _keyFrameList.Get(Math.Max(0, _keyFrameList.Length - 1 - (_frameWindow * 2)));
            end = _frameCount;
        }

        if (_keyframes != null)
        {
            start = start + 1;
            end = end - 1;
        }

        cancellationToken.ThrowIfCancellationRequested();
        _backwards.RequestFrameRange(start, middle - start, cancellationToken);
        _forwards.RequestFrameRange(middle, end - middle, cancellationToken);

        var removed = _cache.ClearOutOfRangeCacheFrames(
            start,
            end,
            x => _keyFrameList.IsKeyFrameInRadius(x, keyFrameIndex, _keyFrameRadius));
        OnFramesUncached?.Invoke(this, removed);
    }

    public void EnterPlayMode(CancellationToken cancellationToken = default)
    {
        EnterPlayMode(SeekDirection.FORWARDS, cancellationToken);
    }

    public void EnterReversePlayMode(CancellationToken cancellationToken = default)
    {
        EnterPlayMode(SeekDirection.BACKWARDS, cancellationToken);
    }

    private void EnterPlayMode(SeekDirection direction, CancellationToken cancellationToken = default)
    {
        if (IsPlaying || !IsOpen || VideoInfo is null || VideoInfo.Fps <= 0)
            return;

        IsPlaying = true;
        _playbackDirection = direction;
        _playbackFrameIndex = Math.Clamp(_lastFrameIndex >= 0 ? _lastFrameIndex : 0, 0, Math.Max(0, _frameCount - 1));
        _playbackReadAheadStart = _playbackFrameIndex;
        _playbackReadAheadEnd = _playbackFrameIndex + 1;

        _playbackCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var token = _playbackCts.Token;
        _ = Task.Run(() => PlaybackLoop(token), token);
    }

    public void ExitPlayMode()
    {
        if (!IsPlaying) return;

        IsPlaying = false;
        _playbackCts?.Cancel();
        _playbackCts?.Dispose();
        _playbackCts = null;

        _forwards.CancelPendingRequests();
        _backwards.CancelPendingRequests();
        if (HasAudio)
        {
            _audio!.CancelPendingRequests();
        }

        OnPlaybackStopped?.Invoke(this, EventArgs.Empty);
    }

    private async Task PlaybackLoop(CancellationToken cancellationToken)
    {
        try
        {
            var lookaheadFrames = Math.Max(30, (int)(VideoInfo!.Fps * PlaybackLookaheadSeconds));

            RequestPlaybackReadAhead(lookaheadFrames, cancellationToken);

            while (!cancellationToken.IsCancellationRequested)
            {
                var rate = PlaybackRate > 0 ? PlaybackRate : 1.0;
                await Task.Delay(TimeSpan.FromSeconds(1.0 / (VideoInfo.Fps * rate)), cancellationToken);
                if (_playbackDirection == SeekDirection.FORWARDS && _playbackFrameIndex >= _frameCount)
                {
                    break; // reached the end
                }
                if (_playbackDirection == SeekDirection.BACKWARDS && _playbackFrameIndex < 0)
                {
                    break; // reached the beginning
                }

                // If read-ahead hasn't caught up to this tick's frame yet, skip rendering/audio
                // for it and let the next tick retry with the next frame index - playback stays
                // paced to the video clock rather than blocking on decode.
                if (_cache.TryGet(_playbackFrameIndex, out _))
                {
                    _lastFrameIndex = _playbackFrameIndex;
                    OnPlaybackFrameAdvanced?.Invoke(this, _playbackFrameIndex);
                }

                _playbackFrameIndex += _playbackDirection == SeekDirection.FORWARDS ? 1 : -1;

                var needsMoreReadAhead = _playbackDirection == SeekDirection.FORWARDS
                    ? _playbackFrameIndex >= _playbackReadAheadEnd - lookaheadFrames / 2
                    : _playbackFrameIndex <= _playbackReadAheadStart + lookaheadFrames / 2;
                if (needsMoreReadAhead)
                {
                    RequestPlaybackReadAhead(lookaheadFrames, cancellationToken);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // ExitPlayMode() was called; normal stop.
        }
        finally
        {
            var notifyStopped = IsPlaying;
            IsPlaying = false;
            if (notifyStopped)
            {
                OnPlaybackStopped?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private void RequestPlaybackReadAhead(int lookaheadFrames, CancellationToken cancellationToken)
    {
        if (_playbackDirection == SeekDirection.FORWARDS)
        {
            var start = _playbackReadAheadEnd;
            var count = Math.Min(lookaheadFrames, _frameCount - start);
            if (count <= 0) return;

            _forwards.RequestFrameRange(start, count, cancellationToken);
            if (HasAudio)
            {
                _audio!.RequestAudioRange(start, count, cancellationToken);
            }
            _playbackReadAheadEnd = start + count;
        }
        else
        {
            var start = Math.Max(0, _playbackReadAheadStart - lookaheadFrames);
            var count = _playbackReadAheadStart - start;
            if (count <= 0) return;

            _backwards.RequestFrameRange(start, count, cancellationToken);
            if (HasAudio)
            {
                _audio!.RequestAudioRange(start, count, cancellationToken);
            }
            _playbackReadAheadStart = start;
        }

        var removed = _cache.ClearOutOfRangeCacheFrames(_playbackReadAheadStart, _playbackReadAheadEnd, _ => false);
        OnFramesUncached?.Invoke(this, removed);
    }

    private void RequestUncachedFrame(int frameIndex, CancellationToken cancellationToken)
    {
        if (!IsOpen)
        {
            return;
        }

        CancellationTokenSource requestCts;
        lock (_uncachedRequestLock)
        {
            if (_uncachedRequestedFrameIndex == frameIndex)
            {
                return;
            }

            CancelUncachedRequest();
            _uncachedRequestedFrameIndex = frameIndex;
            requestCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            _uncachedRequestCts = requestCts;
        }

        _ = Task.Run(() =>
        {
            try
            {
                requestCts.Token.ThrowIfCancellationRequested();
                var direction = frameIndex - _lastFrameIndex >= 0 ? SeekDirection.FORWARDS : SeekDirection.BACKWARDS;
                _lastFrameIndex = frameIndex;

                if (HasAudio)
                {
                    if (direction == SeekDirection.BACKWARDS)
                    {
                        _reverseAudioFrames[frameIndex] = 0;
                    }
                    _audio!.CancelPendingRequests();
                    _audio.RequestAudioRange(frameIndex, 1, requestCts.Token);
                }

                var engine = direction == SeekDirection.BACKWARDS ? _backwards : _forwards;
                engine.RequestFrameSet([frameIndex], requestCts.Token);
            }
            catch (OperationCanceledException)
            {
            }
        }, requestCts.Token);
    }

    private void CancelUncachedRequest()
    {
        _uncachedRequestCts?.Cancel();
        _uncachedRequestCts = null;
        _forwards.CancelPendingRequests();
        _backwards.CancelPendingRequests();
    }

    private int _keyFramesLoaded = 0;

    private void KeyframeFrameReady(object? _, (int FrameIndex, ICachedFrame Frame) e)
    {
        _cache.Add(e.FrameIndex, e.Frame);
        OnFrameCached?.Invoke(this, e.FrameIndex);

        _keyFramesLoaded++;

        if (_keyFramesLoaded == _keyFrameList.Length && _disposeKeyFramesAfterLoad && _keyframes != null)
        {
            _keyframes.OnFrameReady -= KeyframeFrameReady;
            _keyframes.Dispose();
            _keyframes = null;
        }
    }

    private void ForwardsFrameReady(object? _, (int FrameIndex, ICachedFrame Frame) e)
    {
        CacheDecodedFrame(e.FrameIndex, e.Frame);
    }

    private void BackwardsFrameReady(object? _, (int FrameIndex, ICachedFrame Frame) e)
    {
        CacheDecodedFrame(e.FrameIndex, e.Frame);
    }

    private void CacheDecodedFrame(int frameIndex, ICachedFrame frame)
    {
        if (!CachingEnabled)
        {
            if (frameIndex != _uncachedRequestedFrameIndex)
            {
                frame.Dispose();
                return;
            }

            _cache.Clear();
        }

        _cache.Add(frameIndex, frame);
        OnFrameCached?.Invoke(this, frameIndex);
    }

    private void AudioReady(object? _, (int FrameIndex, AudioChunk Audio) e)
    {
        var shouldReverse = _reverseAudioFrames.TryRemove(e.FrameIndex, out var __)
            || (IsPlaying && _playbackDirection == SeekDirection.BACKWARDS);
        OnAudioReady?.Invoke(this, shouldReverse ? (e.FrameIndex, ReverseAudio(e.Audio)) : e);
    }

    private static AudioChunk ReverseAudio(AudioChunk audio)
    {
        const int bytesPerSample = 2;
        var bytesPerFrame = Math.Max(bytesPerSample, audio.Channels * bytesPerSample);
        var reversed = new byte[audio.Pcm.Length];
        for (var src = 0; src + bytesPerFrame <= audio.Pcm.Length; src += bytesPerFrame)
        {
            var dst = audio.Pcm.Length - bytesPerFrame - src;
            Buffer.BlockCopy(audio.Pcm, src, reversed, dst, bytesPerFrame);
        }
        return audio with { Pcm = reversed };
    }
}
