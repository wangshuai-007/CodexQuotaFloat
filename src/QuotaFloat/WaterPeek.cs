using System.Windows;
using System.Windows.Controls;
using QuotaFloat.Core;

namespace QuotaFloat;

public sealed partial class AccountPeekWindow
{
    /// <summary>当前小卡是否展示全部有效账号的总体水位。</summary>
    public bool IsWater { get; private set; }

    /// <summary>展示总体5h/7天/月剩余百分比，月窗口独立汇总。</summary>
    public void UpdateWater(IReadOnlyList<AccountQuota> values, DateTimeOffset now, string source, string? error)
    {
        IsWater = true;
        IsTraffic = false;
        AccountId = null;
        Title = "Codex 总体剩余额度";
        body.Children.Clear();
        body.Children.Add(new TextBlock { Text = "总体剩余额度", FontSize = 14, FontWeight = FontWeights.SemiBold });
        body.Children.Add(new TextBlock { Text = source + " · 有效账号等权平均", FontSize = 11,
            Foreground = Resource("Muted"), Margin = new Thickness(0, 3, 0, 9) });
        foreach (var column in WaterColumns.Build(values, now, QuotaDisplayMode.Split))
            Metric(column.Label, column.Remaining, column.Id == "m" ? "Month" : column.Id == "7d" ? "Week" : "Five",
                column.Id == "m" && column.NextReset is { } reset ? $"重置 {reset.LocalDateTime:MM/dd HH:mm}" : $"{column.AccountCount} 个有效账号");
        if (values.Any(WaterColumns.HasMonth))
        {
            var months = values.Where(account => !account.ExcludedMetrics.Contains("m-time"))
                .Select(account => ResetCycleProgress.MonthElapsed(account, now)).OfType<double>().ToArray();
            Metric("月已过时间", error is null && months.Length > 0 ? months.Average() : null, "Cycle",
                months.Length > 0 && error is null ? $"{months.Length} 个已知月周期" : "月周期未知");
        }
        var cycle = ResetCycleProgress.Calculate(values, now);
        body.Children.Add(new TextBlock { Text = cycle is { } elapsed ? $"边框时间进度 {elapsed:0}% · 周/月周期等权平均" : "边框时间进度未知",
            FontSize = 11, Foreground = Resource("Cycle"), TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = error ?? (values.Any(account => account.CachedAt is not null)
            ? "部分账号显示上次取样 · 时间见账号详情"
            : "各周期独立汇总 · 不计入已排除、失效或未知窗口"),
            FontSize = 11, Foreground = Resource(error is null ? "Muted" : "Danger"),
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 5, 0, 0) });
    }
}
