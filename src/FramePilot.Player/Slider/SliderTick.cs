namespace FramePilot.Player.Slider;

public class SliderTick
{
    public int Value { get; set; }
    public string Text { get; set; } = string.Empty;

    public SliderTick() { }

    public SliderTick(int value, string text)
    {
        Value = value;
        Text = text;
    }
}
