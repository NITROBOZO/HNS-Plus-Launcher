namespace WheelWizard.CrashReporting;

public static class CrashReportingExtensions
{
    public static IServiceCollection AddCrashReporting(this IServiceCollection services)
    {
        services.AddSingleton<ICrashReportEnvironment, CrashReportEnvironment>();
        services.AddSingleton<ICrashReportCollector, CrashReportCollector>();
        return services;
    }
}
