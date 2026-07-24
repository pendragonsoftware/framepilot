using Microsoft.Extensions.Logging;

namespace FramePilot.Player.Sample;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder
            .UseMauiApp<App>()
            .UseFramePilot(x =>
            {
                x.RamCacheBudgetMb = 256;
                x.GpuCacheBudgetMb = 512;
                x.UseGpu = Preferences.Default.Get(SamplePreferences.UseGpuKey, x.UseGpu);
            });

#if DEBUG
        builder.Logging.AddDebug();
#endif
        /*AppDomain.CurrentDomain.UnhandledException += (s, e) =>
              System.Diagnostics.Debug.WriteLine($"[FATAL] UnhandledException: {e.ExceptionObject}");

          TaskScheduler.UnobservedTaskException += (s, e) =>
          {
              System.Diagnostics.Debug.WriteLine($"[FATAL] UnobservedTaskException: {e.Exception}");
              e.SetObserved();
          };

          AppDomain.CurrentDomain.FirstChanceException += (s, e) =>
              System.Diagnostics.Debug.WriteLine($"[FirstChance] {e.Exception.GetType().Name}: {e.Exception.Message}");*/

        return builder.Build();
    }
}
