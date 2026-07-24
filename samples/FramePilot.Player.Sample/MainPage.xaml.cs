using FramePilot.Engine;

namespace FramePilot.Player.Sample;

public partial class MainPage : ContentPage
{
    private readonly IVideoEngineManager _videoEngine;

    public MainPage(IVideoEngineManager videoEngine)
    {
        InitializeComponent();

        _videoEngine = videoEngine;

        Video.Engine = videoEngine;
        Controls.Engine = videoEngine;

        CacheModeLabel.Text = videoEngine.IsGpuMode
            ? "Cache budgets - GPU (VRAM) active"
            : "Cache budgets - RAM active";
        UseGpuSwitch.IsToggled = videoEngine.IsGpuMode;
        UpdateUseGpuLabel();
        RamCacheBudgetSlider.Value = videoEngine.RequestedRamCacheBudgetMb;
        GpuCacheBudgetSlider.Value = videoEngine.RequestedGpuCacheBudgetMb;
        UpdateCacheBudgetLabel();

        videoEngine.OnCacheBudgetApplied += (_, __) => Dispatcher.Dispatch(UpdateCacheBudgetLabel);
        videoEngine.OnFrameCached += (_, __) => Dispatcher.Dispatch(UpdateCacheBudgetLabel);
        videoEngine.OnFramesUncached += (_, __) => Dispatcher.Dispatch(UpdateCacheBudgetLabel);

        //_ = videoEngine.Open("D:\\Pictures\\iPhone\\Test\\video18.mov");
        _ = videoEngine.Open("D:\\Pictures\\iPhone\\TestDestinationPhone\\CDMF3043.MP4");

        //_ = videoEngine.Open("D:\\Pictures\\iPhone\\Android4Feb17\\20160924_110939.mp4");

        //Video.Source = "D:\\Pictures\\iPhone\\Test\\video18.mov";
        //Video.Source = "D:\\Pictures\\iPhone\\Android4Feb17\\20160924_110939.mp4";
    }

    private void PlaybackRateRadio_CheckedChanged(object? sender, CheckedChangedEventArgs e)
    {
        if (!e.Value || sender is not RadioButton radioButton) return;

        var rate = Convert.ToDouble(radioButton.Value);
        _videoEngine.PlaybackRate = rate;
        Video.PlaybackRate = rate;
    }

    private void RamCacheBudgetSlider_ValueChanged(object? sender, ValueChangedEventArgs e)
    {
        _videoEngine.SetRamCacheBudgetMb((int)e.NewValue);
        UpdateCacheBudgetLabel();
    }

    private void GpuCacheBudgetSlider_ValueChanged(object? sender, ValueChangedEventArgs e)
    {
        _videoEngine.SetGpuCacheBudgetMb((int)e.NewValue);
        UpdateCacheBudgetLabel();
    }

    private void SettingsToggleButton_Clicked(object? sender, EventArgs e)
    {
        SettingsPanel.IsVisible = !SettingsPanel.IsVisible;
        SettingsToggleButton.Opacity = SettingsPanel.IsVisible ? 1 : 0.88;
    }

    private async void UseGpuSwitch_Toggled(object? sender, ToggledEventArgs e)
    {
        Preferences.Default.Set(SamplePreferences.UseGpuKey, e.Value);
        UpdateUseGpuLabel();

        if (e.Value != _videoEngine.IsGpuMode)
        {
            await DisplayAlertAsync("Restart required",
                $"GPU use will be {(e.Value ? "enabled" : "disabled")} the next time the app starts.",
                "OK");
        }
    }

    private void UpdateUseGpuLabel()
    {
        UseGpuLabel.Text = UseGpuSwitch.IsToggled == _videoEngine.IsGpuMode
            ? "(active)"
            : "(applies on restart)";
    }

    private void UpdateCacheBudgetLabel()
    {
        if (_videoEngine.IsGpuMode)
        {
            RamCacheBudgetLabel.Text =
                $"{_videoEngine.RequestedRamCacheBudgetMb} MB requested (inactive)";
            GpuCacheBudgetLabel.Text =
                $"{_videoEngine.RequestedGpuCacheBudgetMb} MB requested (~{_videoEngine.EffectiveCacheBudgetMb} MB effective, {_videoEngine.CachedFrameCount} frames cached)";
        }
        else
        {
            RamCacheBudgetLabel.Text =
                $"{_videoEngine.RequestedRamCacheBudgetMb} MB requested (~{_videoEngine.EffectiveCacheBudgetMb} MB effective, {_videoEngine.CachedFrameCount} frames cached)";
            GpuCacheBudgetLabel.Text =
                $"{_videoEngine.RequestedGpuCacheBudgetMb} MB requested (inactive)";
        }
    }
}
