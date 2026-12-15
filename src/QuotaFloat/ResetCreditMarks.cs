using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using QuotaFloat.Core;

namespace QuotaFloat;

internal static class ResetCreditMarks
{
    internal static WrapPanel? Create(AccountRow row, AccountQuota account, DateTimeOffset now,
        Action<AccountQuota, QuotaResetCredit>? redeem, out WrapPanel? expandedMarks)
    {
        expandedMarks = null;
        var cards = AvailableCards(account, now);
        if (cards.Length == 0) return null;
        var stack = new WrapPanel { Name = "ResetCards", Orientation = Orientation.Horizontal, Background = Brushes.Transparent,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) };
        var extra = new WrapPanel { Name = "ExtraResetCards", Margin = new Thickness(32, 6, 0, 0), Visibility = Visibility.Collapsed };
        AutomationProperties.SetName(stack, $"可用重置卡 {cards.Length} 张");
        for (var i = 0; i < Math.Min(cards.Length, 10); i++)
        {
            var card = cards[i];
            FrameworkElement mark;
            if (card.Id is not null && redeem is not null)
            {
                var button = new Button { Width = 21, MinWidth = 21, Height = 22, MinHeight = 22, Padding = new Thickness(0),
                    Margin = new Thickness(0, 0, 3, 0), Content = Glyph(card, now) };
                button.Click += (_, _) => redeem(account, card);
                mark = button;
            }
            else
                mark = new Border { Width = 21, Height = 22, Margin = new Thickness(0, 0, 3, 0),
                    Child = Glyph(card, now), Background = Brushes.Transparent };
            AutomationProperties.SetName(mark, $"{(mark is Button ? "使用" : "")}重置卡 {i + 1}，{Expiry(card)}");
            mark.ToolTip = ExpiryHint(card, now);
            mark.ToolTipOpening += (_, _) => mark.ToolTip = ExpiryHint(card, DateTimeOffset.Now);
            (i < 3 ? stack : extra).Children.Add(mark);
        }
        if (extra.Children.Count > 0)
        {
            expandedMarks = extra;
            var overflow = new TextBlock { Text = $"+{cards.Length - 3}", FontSize = 11, VerticalAlignment = VerticalAlignment.Center,
                Foreground = (Brush)Application.Current.FindResource("Muted") };
            stack.Children.Add(overflow);
            if (cards.Length > 10)
                extra.Children.Add(new TextBlock { Text = $"+{cards.Length - 10}", FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center, Foreground = overflow.Foreground });
            void Expand(bool expanded)
            {
                extra.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
                // 保持标题栏宽度，避免鼠标下的前三张卡在展开时横移。
                overflow.Visibility = expanded ? Visibility.Hidden : Visibility.Visible;
            }
            stack.MouseEnter += (_, _) => Expand(true);
            stack.GotKeyboardFocus += (_, _) => Expand(true);
            row.IsKeyboardFocusWithinChanged += (_, _) => { if (!row.IsKeyboardFocusWithin && !row.IsMouseOver) Expand(false); };
            row.MouseLeave += (_, _) => { if (!stack.IsKeyboardFocusWithin && !extra.IsKeyboardFocusWithin) Expand(false); };
        }
        return stack;
    }

    private static string ExpiryHint(QuotaResetCredit card, DateTimeOffset now) =>
        card.Id is null ? "到期时间未提供 · 暂不可使用" :
        card.ExpiresAt is { } expiry ? $"{(expiry <= now ? "已到期" : QuotaMath.Countdown(expiry, now))}\n{Expiry(card)}" :
        Expiry(card);

    internal static StackPanel? CreateCountMarks(AccountQuota? account, DateTimeOffset now)
    {
        if (account is null) return null;
        var cards = AvailableCards(account, now);
        var count = cards.Length;
        if (count == 0) return null;
        var marks = new StackPanel { Name = "ResetCountMarks", Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), IsHitTestVisible = false };
        AutomationProperties.SetName(marks, $"可用重置卡 {count} 张");
        for (var i = 0; i < Math.Min(3, count); i++)
        {
            var glyph = Glyph(cards[i], now);
            glyph.Margin = new Thickness(0, 0, 5, 0);
            marks.Children.Add(glyph);
        }
        if (count > 3)
            marks.Children.Add(new TextBlock { Text = $"+{count - 3}", FontSize = 11,
                Foreground = (Brush)Application.Current.FindResource("Muted"), VerticalAlignment = VerticalAlignment.Center });
        return marks;
    }

    private static QuotaResetCredit[] AvailableCards(AccountQuota account, DateTimeOffset now) =>
        account.ResetCredits.Where(card => card.IsAvailable(now))
            .OrderBy(card => card.ExpiresAt ?? DateTimeOffset.MaxValue).ToArray();

    private static System.Windows.Shapes.Path Glyph(QuotaResetCredit card, DateTimeOffset now) => new()
    {
        Width = 11, Height = 11, Stretch = Stretch.Uniform,
        Data = Geometry.Parse("M 10,4 H 13 V 1 M 13,4 C 10,0 3,1 2,6 C 1,11 7,14 11,11 C 12,10 13,9 13,8"),
        Stroke = (Brush)Application.Current.FindResource(ExpiryColor(card, now)), StrokeThickness = 1.55,
        StrokeEndLineCap = PenLineCap.Round, StrokeStartLineCap = PenLineCap.Round, IsHitTestVisible = false
    };

    private static string ExpiryColor(QuotaResetCredit card, DateTimeOffset now) =>
        (card.ExpiresAt - now)?.TotalDays switch
        {
            >= 7 => "Week",
            > 3 => "Cycle",
            <= 3 => "Danger",
            _ => "Muted"
        };

    internal static string Expiry(QuotaResetCredit card) => card.ExpiresAt is { } expiry ?
        $"到期 {expiry.LocalDateTime:yyyy-MM-dd HH:mm}" : "到期时间未提供";
}
