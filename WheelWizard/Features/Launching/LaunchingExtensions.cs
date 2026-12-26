using WheelWizard.HnsPlus;
using WheelWizard.Recomp;

namespace WheelWizard.Launching;

public static class LaunchingExtensions
{
    public static IServiceCollection AddLaunching(this IServiceCollection services)
    {
        services.AddSingleton<IRetroRewindLaunchDescriptor, RetroRewindLaunchDescriptor>();
        services.AddSingleton<IDolphinLaunchService, DolphinLaunchService>();
        services.AddSingleton<IRetroRewindLaunchService, RetroRewindLaunchService>();
        services.AddSingleton<Func<RrLauncher>>(provider => () => provider.GetRequiredService<RrLauncher>());
        services.AddSingleton<Func<RecompLauncher?>>(provider => () => provider.GetService<RecompLauncher>());
        services.AddTransient<RrLauncher>();
        services.AddTransient<RrBetaLauncher>();
        services.AddTransient<HnsLauncherPage>();
        services.AddTransient<HnsLauncher>();
        services.AddSingleton<Func<HnsLauncherPage>>(provider => () => provider.GetRequiredService<HnsLauncherPage>());
        services.AddSingleton<Func<HnsLauncher>>(provider => () => provider.GetRequiredService<HnsLauncher>());
        services.AddSingleton<ILauncherProvider, LauncherProvider>();
        return services;
    }
}
