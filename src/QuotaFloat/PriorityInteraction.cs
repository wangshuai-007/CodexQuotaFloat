using System.Windows;
using QuotaFloat.Core;

namespace QuotaFloat;

public partial class MainWindow
{
    private bool PrioritySortActive => settings.SortAccountsByCpaPriority && !settings.UseDemo && !settings.UseLocalAuth;

    private async void OnEditPriorityRequested(AccountQuota account, int value)
    {
        if (session.WritingPriority || account.CpaPriority is not { } old || account.CpaPriorityTarget is not { } target || old == value) return;
        await SaveCpaPrioritiesAsync([new(account.Id, target, old, value)]);
    }

    private async Task MoveCpaPriorityAsync(string id, int destination)
    {
        if (session.WritingPriority || session.Loading || session.Error is not null) return;
        var rows = CpaPriority.Sort(DisplayAccounts);
        var changes = CpaPriority.Move(rows, id, destination);
        if (changes is null)
        {
            MessageBox.Show(details, "不能在当前位置分配优先级。可用账号优先级旁的上下箭头调整。",
                "CPA 优先级", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        if (changes.Count == 0) return;
        if (changes.Count > 1 && MessageBox.Show(details,
            $"目标位置没有空余优先级。此次移动会修改 {changes.Count} 个账号的 CPA 优先级，影响实际路由。继续吗？",
            "调整 CPA 优先级", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        await SaveCpaPrioritiesAsync(changes);
    }

    private async Task SaveCpaPrioritiesAsync(IReadOnlyList<CpaPriorityChange> changes)
    {
        details.SetPriorityFeedback(null);
        var message = await session.WritePrioritiesAsync(changes);
        if (IsLoaded) details.SetPriorityFeedback(message);
    }
}
