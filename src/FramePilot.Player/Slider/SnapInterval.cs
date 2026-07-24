namespace FramePilot.Player.Slider;

public class SnapInterval
{
    private int[] _values;

    public IReadOnlyList<int> GetPoints() => _values;

    private SnapInterval(int[] values)
    {
        Array.Sort(values);
        _values = values;
    }

    public bool ShouldSnapTo(int value, out int snapValue)
    {
        int idx = Array.BinarySearch(_values, value);
        if (idx >= 0)
        {
            snapValue = value;
            return true;
        }

        idx = ~idx; // next higher index
        if (idx == 0)
            snapValue = _values[0];
        else if (idx >= _values.Length)
            snapValue = _values[^1];
        else
        {
            int lower = _values[idx - 1];
            int higher = _values[idx];
            snapValue = Math.Abs(value - lower) <= Math.Abs(value - higher) ? lower : higher;
        }
        return false;
    }

    public bool Add(params int[] values)
    {
        if (values == null || values.Length == 0)
            return false;

        // merge sorted arrays efficiently
        var set = new HashSet<int>(_values);
        bool changed = false;
        foreach (var v in values)
        {
            if (set.Add(v))
                changed = true;
        }

        if (changed)
        {
            _values = set.OrderBy(v => v).ToArray();
        }

        return changed;
    }

    public bool Remove(params int[] values)
    {
        if (values == null || values.Length == 0 || _values.Length == 0)
            return false;

        var removeSet = new HashSet<int>(values);
        var newArr = _values.Where(v => !removeSet.Contains(v)).ToArray();

        bool changed = newArr.Length != _values.Length;
        if (changed)
            _values = newArr;

        return changed;
    }

    public void AddRange(int min, int max)
    {
        var points = new List<int>();
        for (var i = min; i <= max; i ++)
        {
            points.Add(i);
        }
        Add(points.ToArray());
    }

    public static SnapInterval FromValues(int[] points) => new SnapInterval(points);
}