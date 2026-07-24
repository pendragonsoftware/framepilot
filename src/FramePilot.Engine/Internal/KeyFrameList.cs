namespace FramePilot.Engine.Internal;

internal class KeyFrameList
{
    private int[] _keyFrameIndices = [];

    public void Set(int[] keyFrameIndices)
    {
        _keyFrameIndices = keyFrameIndices;
    }

    public int Get(int index)
    {
        return _keyFrameIndices[index];
    }

    public int Length => _keyFrameIndices.Length;

    public bool GetKeyFrameForFrameIndex(int frameIndex, out int keyFrameIndex)
    {
        var keys = _keyFrameIndices;
        keyFrameIndex = 0;
        if (keys.Length == 0) return false;

        int lo = 0, hi = keys.Length - 1, ans = 0;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            if (keys[mid] <= frameIndex) { ans = mid; lo = mid + 1; }
            else hi = mid - 1;
        }

        keyFrameIndex = ans;
        return keys[ans] == frameIndex;
    }

    public bool IsKeyFrameInRadius(int frameIndexToCheck, int currentKeyFrameIndex, int keyFrameRadius)
    {
        var keyFramesInRadius = GetKeyFramesInRadius(currentKeyFrameIndex, keyFrameRadius);
        var index = _keyFrameIndices.IndexOf(frameIndexToCheck);
        if (index >= 0)
        {
            var min = keyFramesInRadius.Min();
            var max = keyFramesInRadius.Max();
            return frameIndexToCheck >= min && frameIndexToCheck <= max;
        }
        return false;
    }

    public int[] GetKeyFramesInRadius(int keyFrameIndex, int keyFrameRadius)
    {
        var keyFrameIndicies = new List<int>();
        var min = Math.Max(0, keyFrameIndex - keyFrameRadius);
        var max = Math.Min(_keyFrameIndices.Length - 1, keyFrameIndex + keyFrameRadius);
        for (var i = min; i <= max; i++)
        {
            keyFrameIndicies.Add(_keyFrameIndices[i]);
        }
        return keyFrameIndicies.ToArray();
    }

    public (int StartFrameIndex, int MiddleFrameIndex, int EndFrameIndex) GetBoundingKeyFrameIndices(int keyFrameIndex, int frameWindow)
    {
        var startKeyFrameIndex = Math.Max(0, keyFrameIndex - frameWindow);
        var endKeyFrameIndex = Math.Min(_keyFrameIndices.Length - 1, keyFrameIndex + frameWindow);
        return (_keyFrameIndices[startKeyFrameIndex], _keyFrameIndices[keyFrameIndex], _keyFrameIndices[endKeyFrameIndex]);
    }
}
