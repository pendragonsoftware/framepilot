using System.Collections.Concurrent;

namespace FramePilot.Engine.Internal;

internal class KeyFrameCache : IDisposable
{
    private readonly ConcurrentDictionary<int, ICachedFrame> _cache = new();

    public int Count => _cache.Count;

    public void Dispose()
    {
        Clear();
    }

    public ICachedFrame Get(int index)
    {
        var frame = _cache[index];
        return frame;
    }

    public bool TryGet(int index, out ICachedFrame frame)
    {
        return _cache.TryGetValue(index, out frame!);
    }

    public void Add(int frameIndex, ICachedFrame frame)
    {
        _cache.AddOrUpdate(frameIndex, frame, (_, __) =>
        {
            __.Dispose();
            return frame;
        });
    }

    public void Clear()
    {
        foreach (var kvp in _cache)
        {
            kvp.Value.Dispose();
        }
        _cache.Clear();
    }

    public int[] FilterOutAlreadyCached(int[] keyFrameIndicies)
    {
        var uncached = new List<int>();
        foreach (var index in keyFrameIndicies)
        {
            if (!_cache.ContainsKey(index))
            {
                uncached.Add(index);
            }
        }
        return uncached.ToArray();
    }

    public int[] ClearOutOfRangeCacheFrames(int start, int end, Func<int, bool> skipPredicate)
    {
        var removed = new List<int>();
        foreach (var cached in _cache)
        {
            if (skipPredicate(cached.Key)) continue;

            if (cached.Key < start || cached.Key > end)
            {
                _cache.TryRemove(cached);
                cached.Value.Dispose();
                removed.Add(cached.Key);
            }
        }
        return removed.ToArray();
    }
}
