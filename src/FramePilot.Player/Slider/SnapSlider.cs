namespace FramePilot.Player.Slider;

public class SnapValueChangedEventArgs(int oldValue, int newValue, bool finishedDrag) : ValueChangedEventArgs(oldValue, newValue)
{
    public bool FinishedDrag => finishedDrag;
}

public class SnapSlider : GraphicsView
{
    #region Bindable Properties
    public static readonly BindableProperty MinimumProperty =
        BindableProperty.Create(nameof(Minimum), typeof(int), typeof(SnapSlider), 0,
            propertyChanged: (b, o, n) => ((SnapSlider)b).OnRangeChanged());

    public static readonly BindableProperty MaximumProperty =
        BindableProperty.Create(nameof(Maximum), typeof(int), typeof(SnapSlider), 1,
            propertyChanged: (b, o, n) => ((SnapSlider)b).OnRangeChanged());

    public static readonly BindableProperty ValueProperty =
        BindableProperty.Create(nameof(Value), typeof(int), typeof(SnapSlider), 0,
            BindingMode.TwoWay,
            propertyChanged: (b, o, n) => ((SnapSlider)b).OnExternalValueChanged());

    public static readonly BindableProperty SnapIntervalProperty =
        BindableProperty.Create(nameof(SnapInterval), typeof(SnapInterval), typeof(SnapSlider),
            propertyChanged: (b, o, n) => ((SnapSlider)b).Invalidate());

    public static readonly BindableProperty TrackThicknessProperty =
        BindableProperty.Create(nameof(TrackThickness), typeof(double), typeof(SnapSlider), 6d,
            propertyChanged: (b, o, n) => ((SnapSlider)b).Invalidate());

    public static readonly BindableProperty ThumbRadiusProperty =
        BindableProperty.Create(nameof(ThumbRadius), typeof(double), typeof(SnapSlider), 10d,
            propertyChanged: (b, o, n) => ((SnapSlider)b).Invalidate());

    public static readonly BindableProperty TrackColorProperty =
        BindableProperty.Create(nameof(TrackColor), typeof(Color), typeof(SnapSlider), Colors.Gray,
            propertyChanged: (b, o, n) => ((SnapSlider)b).Invalidate());

    /*public static readonly BindableProperty ActiveTrackColorProperty =
        BindableProperty.Create(nameof(ActiveTrackColor), typeof(Color), typeof(SnapSlider), Colors.White,
            propertyChanged: (b, o, n) => ((SnapSlider)b).Invalidate());*/

    public static readonly BindableProperty ThumbColorProperty =
        BindableProperty.Create(nameof(ThumbColor), typeof(Color), typeof(SnapSlider), Colors.White,
            propertyChanged: (b, o, n) => ((SnapSlider)b).Invalidate());

    public static readonly BindableProperty HitboxHeightProperty =
        BindableProperty.Create(nameof(HitboxHeight), typeof(double), typeof(SnapSlider), 32.0d);

    public static readonly BindableProperty SnapPointColorProperty =
    BindableProperty.Create(nameof(SnapPointColor), typeof(Color), typeof(SnapSlider), Colors.Orange,
        propertyChanged: (b, o, n) => ((SnapSlider)b).Invalidate());

    public static readonly BindableProperty NonSnapTrackColorProperty =
        BindableProperty.Create(nameof(NonSnapTrackColor), typeof(Color), typeof(SnapSlider), Colors.Gray,
            propertyChanged: (b, o, n) => ((SnapSlider)b).Invalidate());

    public static readonly BindableProperty SnapPointVisualWidthProperty =
        BindableProperty.Create(nameof(SnapPointVisualWidth), typeof(double), typeof(SnapSlider), 8.0,
            propertyChanged: (b, o, n) => ((SnapSlider)b).Invalidate());

    public static readonly BindableProperty TicksProperty =
        BindableProperty.Create(
            nameof(Ticks),
            typeof(IList<SliderTick>),
            typeof(SnapSlider),
            defaultValue: null,
            propertyChanged: (b, o, n) => ((SnapSlider)b).Invalidate());

    public static readonly BindableProperty TickColorProperty =
        BindableProperty.Create(
            nameof(TickColor),
            typeof(Color),
            typeof(SnapSlider),
            Colors.White,
            propertyChanged: (b, o, n) => ((SnapSlider)b).Invalidate());
    #endregion

    // === Public API ===
    public int Minimum { get => (int)GetValue(MinimumProperty); set => SetValue(MinimumProperty, value); }
    public int Maximum { get => (int)GetValue(MaximumProperty); set => SetValue(MaximumProperty, value); }
    public int Value { get => (int)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public SnapInterval SnapInterval { get => (SnapInterval)GetValue(SnapIntervalProperty); set => SetValue(SnapIntervalProperty, value); }

    public double TrackThickness { get => (double)GetValue(TrackThicknessProperty); set => SetValue(TrackThicknessProperty, value); }
    public double ThumbRadius { get => (double)GetValue(ThumbRadiusProperty); set => SetValue(ThumbRadiusProperty, value); }
    public double HitboxHeight { get => (double)GetValue(HitboxHeightProperty); set => SetValue(HitboxHeightProperty, value); }

    public Color TrackColor { get => (Color)GetValue(TrackColorProperty); set => SetValue(TrackColorProperty, value); }
    //public Color ActiveTrackColor { get => (Color)GetValue(ActiveTrackColorProperty); set => SetValue(ActiveTrackColorProperty, value); }
    public Color ThumbColor { get => (Color)GetValue(ThumbColorProperty); set => SetValue(ThumbColorProperty, value); }
    public Color SnapPointColor { get => (Color)GetValue(SnapPointColorProperty); set => SetValue(SnapPointColorProperty, value); }
    public Color NonSnapTrackColor { get => (Color)GetValue(NonSnapTrackColorProperty); set => SetValue(NonSnapTrackColorProperty, value); }
    public double SnapPointVisualWidth { get => (double)GetValue(SnapPointVisualWidthProperty); set => SetValue(SnapPointVisualWidthProperty, value); }
    public IList<SliderTick>? Ticks
    {
        get => (IList<SliderTick>?)GetValue(TicksProperty);
        set => SetValue(TicksProperty, value);
    }

    public Color TickColor
    {
        get => (Color)GetValue(TickColorProperty);
        set => SetValue(TickColorProperty, value);
    }

    public event EventHandler<SnapValueChangedEventArgs>? ValueChanged;

    public double KeyboardStep { get; set; } = double.NaN;

    private readonly SliderDrawable _drawable;
    private bool _isDragging;
    private bool _internalSet;
    private int _dragValue;
    private double _lastRaisedValue = double.NaN;

    public SnapSlider()
    {
        _drawable = new SliderDrawable(this);
        Drawable = _drawable;
        BackgroundColor = Colors.Transparent;    // makes it hit-testable across platforms
        InputTransparent = false;                // ensure we receive input
        IsEnabled = true;                        // just in case
        HeightRequest = Math.Max(HeightRequest, ThumbRadius * 2 + 32); // non-zero size

        // Pointer / touch interactions
        //StartInteraction += OnStartInteraction;
        //DragInteraction += OnDragInteraction;
        //EndInteraction += OnEndInteraction;

        var ptr = new PointerGestureRecognizer();
        ptr.PointerPressed += OnPointerPressed;
        ptr.PointerMoved += OnPointerMoved;
        ptr.PointerReleased += OnPointerReleased;
        GestureRecognizers.Add(ptr);
    }

    public void AddSnapInterval(int value)
    {
        SnapInterval.Add(value);
        Invalidate();
    }

    public void RemoveSnapIntervals(int[] values)
    {
        SnapInterval.Remove(values);
        Invalidate();
    }

    public void IncrementValue()
    {
        if (Value + 1 > Maximum)
        {
            return;
        }

        SnapInterval.ShouldSnapTo(Value + 1, out var newValue);
        Value = newValue;
    }

    public void DecrementValue()
    {
        if (Value - 1 < Minimum)
        {
            return;
        }

        SnapInterval.ShouldSnapTo(Value - 1, out var newValue);
        Value = newValue;
    }

    private void OnRangeChanged()
    {
        if (Maximum <= Minimum) Maximum = Minimum + 1;
        var coerced = Coerce(Value);
        if (!Value.Equals(coerced))
        {
            _internalSet = true;
            SetValue(ValueProperty, coerced);
            _internalSet = false;
        }
        Invalidate();
    }

    private bool ApproximatelyEqual(double a, double b)
    {
        // Snap points are integers; compare as ints to avoid float drift
        return (int)Math.Round(a) == (int)Math.Round(b);
    }

    private void TryRaiseValueChanged(double newValue, bool finishedDrag)
    {
        if (double.IsNaN(_lastRaisedValue) || !ApproximatelyEqual(newValue, _lastRaisedValue))
        {
            var old = _lastRaisedValue;
            _lastRaisedValue = newValue;
            ValueChanged?.Invoke(this, new SnapValueChangedEventArgs((int)old, (int)newValue, finishedDrag));
        }
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (width > 0 && height > 0)
            Invalidate(); // makes sure TrackSpan() uses a real Width
    }

    private void OnExternalValueChanged()
    {
        if (_internalSet) { Invalidate(); return; }

        // External set -> snap unless we are dragging (during drag we already snapped/live-updated)
        var newVal = (int)GetValue(ValueProperty);
        newVal = Clamp(newVal, Minimum, Maximum);
        if (!_isDragging)
            newVal = MaybeSnap(newVal);

        if (!ApproximatelyEqual(newVal, (int)GetValue(ValueProperty)))
        {
            _internalSet = true;
            SetValue(ValueProperty, newVal);
            _internalSet = false;
        }

        Invalidate();
        TryRaiseValueChanged(newVal, false);
    }

    // === Interaction handlers ===
    private void OnStartInteraction(object? s, TouchEventArgs e)
    {
        if (e.Touches.Length == 0) return;

        var p = e.Touches[0];
        _isDragging = true;
        _dragValue = (int)PixelToValue(p.X);
        ApplyDragValue(_dragValue);
    }

    private void OnDragInteraction(object? s, TouchEventArgs e)
    {
        if (!_isDragging || e.Touches.Length == 0) return;

        var p = e.Touches[0];
        _dragValue = (int)PixelToValue(p.X);
        ApplyDragValue(_dragValue);
    }

    private void OnEndInteraction(object? s, TouchEventArgs e)
    {
        if (!_isDragging) return;

        var final = MaybeSnap(_dragValue);
        SetValueInternal(final, true, false);
        _isDragging = false;
    }

    // ---- Pointer fallback ----
    private void OnPointerPressed(object? s, PointerEventArgs e)
    {
        var el = (VisualElement)this; // ensure element scope
        var pos = e.GetPosition(el);
        if (pos is null) return;

        _isDragging = true;

        _dragValue = (int)PixelToValue((float)pos.Value.X);
        ApplyDragValue(_dragValue);
    }

    private void OnPointerMoved(object? s, PointerEventArgs e)
    {
        if (!_isDragging) return;
        var el = (VisualElement)this;
        var pos = e.GetPosition(el);
        if (pos is null) return;

        _dragValue = (int)PixelToValue((float)pos.Value.X);
        ApplyDragValue(_dragValue);
    }

    private void OnPointerReleased(object? s, PointerEventArgs e)
    {
        if (!_isDragging) return;

        _isDragging = false;
        var final = MaybeSnap(_dragValue);
        SetValueInternal(final, true, true);
    }

    // === Helpers ===
    private double ApplyDragValue(int raw)
    {
        var clamped = Clamp(raw, Minimum, Maximum);
        var live = MaybeSnap(clamped);   // always snap
        SetValueInternal(live, true, false);
        return live;
    }

    private void SetValueInternal(int v, bool raiseEvent, bool finishedDrag)
    {
        v = Clamp(v, Minimum, Maximum);

        _internalSet = true;
        SetValue(ValueProperty, v);
        _internalSet = false;

        Invalidate();

        if (raiseEvent)
            TryRaiseValueChanged(v, finishedDrag);
    }

    private double PixelToValue(float x)
    {
        var (x0, x1) = _drawable.TrackSpan();      // same margins as draw
        var width = Math.Max(1f, x1 - x0);

        // If the pointer reports global coords by accident, clamp hard
        // (Shouldn't be necessary, but prevents weird negatives)
        var localX = Math.Clamp(x, 0f, (float)Width);

        var t = (localX - x0) / width;
        t = Math.Clamp(t, 0f, 1f);

        return Minimum + t * (Maximum - Minimum);
    }

    private int MaybeSnap(int v)
    {
        var s = SnapInterval;
        if (s is null) return v;               // no snapping configured

        // Clamp before snapping to avoid out-of-range requests
        var clamped = Math.Clamp(v, Minimum, Maximum);

        s.ShouldSnapTo(clamped, out int snapI);
        // Ensure final value stays within [Minimum, Maximum]
        snapI = Math.Clamp(snapI, Minimum, Maximum);
        return snapI; // return as double
    }

    private int Coerce(int v) => Clamp(v, Minimum, Maximum);
    private static int Clamp(int v, int a, int b) => v < a ? a : v > b ? b : v;
}
