using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using NSubstitute;
using Testably.Abstractions;
using WheelWizard.CustomDistributions;
using WheelWizard.Launching;
using WheelWizard.Settings;
using WheelWizard.Settings.Types;
using WheelWizard.Shared.Calendar;
using WheelWizard.Views.Shell.Controls;
using WheelWizard.Views.Shell.ViewModels;
using WheelWizard.Views.Shell.Views;

namespace WheelWizard.UI.Test;

public class HomePageChristmasTests
{
    [AvaloniaTheory]
    [InlineData(true, "#C70E2F", "#1F7A3D", "#EDEDF1")]
    [InlineData(false, "#FF6581", "#EC163D", "#FFC5CF")]
    public void HomePage_IsOnlyDecoratedAtChristmas(bool christmas, string first, string second, string third)
    {
        var calendar = Substitute.For<ISeasonalCalendar>();
        calendar.IsChristmas.Returns(christmas);
        var settings = Substitute.For<ISettingsManager>();
        settings.IsRecompModeActive().Returns(true);
        var animations = new WhWzSetting<bool>("EnableAnimations", true);
        settings.ENABLE_ANIMATIONS.Returns(animations);
        settings.Get<bool>(animations).Returns(true);
        var model = new HomeViewModel(
            Substitute.For<ILauncherProvider>(),
            Substitute.For<IDolphinLaunchService>(),
            settings,
            Substitute.For<IHomePresentation>(),
            calendar,
            new RealRandomSystem(),
            TimeProvider.System,
            Substitute.For<IRetroRewindBackgroundInstall>()
        );
        var page = new HomePage(model, new RealRandomSystem(), calendar);
        var footer = page.FindControl<Border>("HnsCreditBar")!;
        footer.IsVisible = true;
        var window = new Window
        {
            Content = page,
            Width = 420,
            Height = 750,
        };
        window.Show();
        Assert.Null(page.FindControl<Button>("RewindInvite"));
        var content = page.FindControl<Grid>("CompleteGrid")!;
        Assert.True(content.ClipToBounds);
        Assert.True(footer.Bounds.Height > 0);
        Assert.True(content.Bounds.Bottom <= footer.Bounds.Top);
        Assert.Equal("HNS Plus is an unofficial fork of CLF78's HideNSeek.", page.FindControl<TextBlock>("HnsForkCredit")!.Text);

        Color TrailColor(string name) => ((ISolidColorBrush)page.FindControl<WheelTrail>(name)!.Background!).Color;

        Assert.Equal(Color.Parse(first), TrailColor("HomeTrail1"));
        Assert.Equal(Color.Parse(second), TrailColor("HomeTrail2"));
        Assert.Equal(Color.Parse(third), TrailColor("HomeTrail3"));
        Assert.Equal(christmas, page.FindControl<Snowfall>("Snow")!.IsVisible);
        window.Close();
    }
}
