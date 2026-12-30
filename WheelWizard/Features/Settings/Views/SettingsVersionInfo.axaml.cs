using Avalonia.Controls;
using WheelWizard.Branding;
using WheelWizard.CustomDistributions;
using WheelWizard.HnsPlus;
using WheelWizard.Shared;

namespace WheelWizard.Settings.Views;

public partial class SettingsVersionInfo : UserControl
{
    private ICustomDistributionSingletonService CustomDistributionSingletonService { get; }

    private IBrandingSingletonService BrandingSingletonService { get; }

    public SettingsVersionInfo(
        ICustomDistributionSingletonService customDistributionSingletonService,
        IBrandingSingletonService brandingSingletonService
    )
    {
        CustomDistributionSingletonService = customDistributionSingletonService;
        BrandingSingletonService = brandingSingletonService;
        InitializeComponent();

        RrVersionText.Text = HnsState.IsHnsApp
            ? HnsState.PortableDolphin && !HnsState.IsWiiCompiled
                ? "HNS: beside launcher"
                : "HNS: v" + HnsState.InstalledModVersion
            : "RR: " + CustomDistributionSingletonService.RetroRewind.GetCurrentVersion();

        ReleaseText.Text = DevelopmentMode.IsEnabled ? "Dev" : "Release";
    }

    protected override void OnInitialized()
    {
        var branding = BrandingSingletonService.Branding;
        WhWzVersionText.Text = HnsState.IsHnsApp ? $"HNS Plus: v{branding.Version}" : $"WhWz: v{branding.Version}";
        base.OnInitialized();
    }
}
