using System.Windows;
using QuotaFloat.Core;

namespace QuotaFloat;

public partial class MainWindow
{
    private bool resetDialogOpen;

    private async void OnResetRequested(AccountQuota account, QuotaResetCredit credit)
    {
        if (resetDialogOpen || session.RedeemingReset || credit.Id is not { } id || settings.UseDemo) return;
        resetDialogOpen = true;
        try
        {
            var owner = details.IsVisible ? (Window)details : this;
            if (MessageBox.Show(owner, $"{account.Name}\n{ResetCreditMarks.Expiry(credit)}\n\n使用这张卡将尝试重置该账号的 Codex 额度，成功后消耗一次重置机会。",
                    "使用 Codex 重置卡", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel)
                != MessageBoxResult.OK) return;
            var message = await session.RedeemResetAsync(account.Id, id);
            if (IsLoaded)
                MessageBox.Show(details.IsVisible ? (Window)details : this, message ?? (session.Error is null ?
                    session.Accounts.Any(item => item.Id == account.Id && item.CpaUnavailable)
                        ? "额度已重置，但 CPA 仍标记账号不可用。"
                        : "额度已重置，已重新查询额度和重置卡。"
                    : "服务已确认重置，但额度刷新失败；请稍后手动刷新。"),
                    "Codex 重置结果", MessageBoxButton.OK, message is null ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }
        finally { resetDialogOpen = false; }
    }
}
