using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using QuotaFloat.Core;

namespace QuotaFloat;

internal static class CooldownStatus
{
    internal static TextBlock Create(AccountQuota account, DateTimeOffset now)
    {
        var models = account.CpaFrozenModels;
        var first = models[0];
        var caption = models.Count == 1 ? $"模型冻结 · {first.Model}" : $"模型冻结 · {models.Count} 个（{first.Model} 等）";
        var tooltip = string.Join("\n", models.Select(model =>
            $"{model.Model} · {(model.RetryAt is { } at ? QuotaMath.Countdown(at, now) : "重试时间未知")}"));
        return new TextBlock { Name = "ModelCooldownStatus", Text = caption, ToolTip = tooltip,
            FontSize = 12, Foreground = (Brush)Application.Current.FindResource("Cycle"),
            VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 0, 4) };
    }
}
