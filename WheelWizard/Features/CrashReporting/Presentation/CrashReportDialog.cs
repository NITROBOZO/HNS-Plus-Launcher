using WheelWizard.Shared.MessageTranslations;
using WheelWizard.Views.Dialogs;

namespace WheelWizard.CrashReporting.Presentation;

public sealed class CrashReportDialog : ICrashReportDialog
{
    public Task ShowCrashAsync(CrashReport report)
    {
        var box = new MessageBoxWindow().SetMessageType(MessageBoxWindow.MessageType.Error);
        if (report.Source == CrashReportSource.Dolphin)
        {
            box.SetTitleText(t("message_error.last_session_crashed.title")).SetInfoText(t("message_error.last_session_crashed.extra"));
        }
        else
        {
            var info = t("message_error.game_crashed.extra", new { reason = report.Category });
            if (!string.IsNullOrWhiteSpace(report.Details))
                info += "\n\n" + report.Details;
            box.SetTitleText(t("message_error.game_crashed.title")).SetInfoText(info);
        }

        box.SetFooterText("HNS Plus keeps diagnostics on this computer.");
        return box.ShowDialog();
    }

    public void ShowSetupError(OperationError error, CrashReport report) =>
        MessageTranslationHelper.ShowMessage(error, box => box.SetFooterText("HNS Plus keeps diagnostics on this computer."));

    public Task ShowProblemReportAsync() => Task.CompletedTask;
}
