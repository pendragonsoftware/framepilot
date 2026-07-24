namespace FramePilot.Player.Slider;

internal sealed class SliderDrawable : IDrawable
{
    private readonly SnapSlider _s;

    public SliderDrawable(SnapSlider slider) { _s = slider; }

    public void Draw(ICanvas canvas, RectF dirtyRect)
    {
        canvas.SaveState();

        var centerY = dirtyRect.Center.Y;
        var marginX = Math.Max(_s.ThumbRadius + 4, 10);
        var x0 = (float)(dirtyRect.Left + marginX);
        var x1 = (float)(dirtyRect.Right - marginX);

        // --- 1) Base track (non-snappable) ---
        var trackRect = new Rect(x0, centerY - _s.TrackThickness / 2f, x1 - x0, _s.TrackThickness);
        canvas.FillColor = _s.NonSnapTrackColor;
        canvas.FillRoundedRectangle(trackRect, _s.TrackThickness / 2f);

        // --- 2) Custom ticks underneath the track ---
        var ticks = _s.Ticks;
        if (ticks != null && ticks.Count > 0)
        {
            // Basic geometry for tick lines
            float tickTop = (float)(trackRect.Bottom + 2);   // 2px below track
            float tickBottom = tickTop + 6;                  // length of tick line
            const float labelMargin = 2f;
            const float labelHeight = 14f;                   // label rect height
            const float labelWidth = 40f;                    // label rect width (for centering text)

            canvas.StrokeColor = _s.TickColor;
            canvas.StrokeSize = 1;
            canvas.FontColor = _s.TickColor;
            canvas.FontSize = 10;

            foreach (var tick in ticks)
            {
                // Clamp to slider range just in case
                double v = Math.Clamp(tick.Value, _s.Minimum, _s.Maximum);
                float cx = (float)ValueToX(v, x0, x1);

                // Skip if completely outside track span
                if (cx < x0 - 1 || cx > x1 + 1)
                    continue;

                // Tick line
                canvas.DrawLine(cx, tickTop, cx, tickBottom);

                // Label text, centered under the tick
                if (!string.IsNullOrWhiteSpace(tick.Text))
                {
                    var rect = new RectF(
                        cx - labelWidth / 2f,
                        tickBottom + labelMargin,
                        labelWidth,
                        labelHeight);

                    canvas.DrawString(
                        tick.Text,
                        rect,
                        HorizontalAlignment.Center,
                        VerticalAlignment.Top);
                }
            }
        }

        // --- 3) Snap islands (snappable regions) ---
        var points = _s.SnapInterval?.GetPoints();
        if (points != null && points.Count > 0)
        {
            // visual width in px of each snappable "island"
            var w = Math.Max(2.0d, _s.SnapPointVisualWidth);
            var h = trackRect.Height;
            var r = Math.Min(h, w) / 2d;

            for (int i = 0; i < points.Count; i++)
            {
                double v = Math.Clamp(points[i], _s.Minimum, _s.Maximum);
                float cx = (float)ValueToX(v, x0, x1);

                // Skip islands that would be completely out of view (safety)
                if (cx + w / 2f < x0 - 1 || cx - w / 2f > x1 + 1) continue;

                var island = new Rect(cx - w / 2f, trackRect.Y, w, h);
                canvas.FillColor = _s.SnapPointColor;
                canvas.FillRoundedRectangle(island, r);
            }
        }

        // --- 4) Active track overlay up to current Value ---
        var vx = (float)ValueToX(_s.Value, x0, x1);
        /*var activeRect = new Rect(x0, trackRect.Y, Math.Max(2, vx - x0), trackRect.Height);
        canvas.FillColor = _s.ActiveTrackColor;
        canvas.FillRoundedRectangle(activeRect, _s.TrackThickness / 2f);*/

        // --- 5) Thumb ---
        canvas.FillColor = _s.ThumbColor;
        canvas.StrokeColor = _s.ThumbColor.WithAlpha(0.85f);
        canvas.StrokeSize = 1.5f;
        canvas.FillCircle(vx, centerY, (float)_s.ThumbRadius);
        canvas.DrawCircle(vx, centerY, (float)_s.ThumbRadius);

        canvas.RestoreState();
    }

    // Exposed for interaction math (PixelToValue uses this)
    public (float x0, float x1) TrackSpan()
    {
        // Must match the same margins you use in Draw()
        var marginX = Math.Max(_s.ThumbRadius + 4, 10);
        var x0 = (float)marginX;
        var x1 = (float)Math.Max(x0 + 1, _s.Width - marginX); // ensure > x0
        return (x0, x1);
    }

    double ValueToX(double v, float x0, float x1)
    {
        var range = Math.Max(1e-9, (_s.Maximum - _s.Minimum));
        var t = (v - _s.Minimum) / range;
        t = Math.Clamp(t, 0, 1);
        return x0 + t * (x1 - x0);
    }
}
