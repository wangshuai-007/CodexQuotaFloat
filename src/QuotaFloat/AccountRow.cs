using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using QuotaFloat.Core;

namespace QuotaFloat;

/// <summary>一行一个账号，三个并排进度区同时保留百分比与重置时间。</summary>
public sealed class AccountRow : Border
{
    public string AccountId { get; }
    public int AccountCount { get; set; }
    public event Action<int>? OrderRequested;
    public event Action<bool>? SortingChanged;
    private readonly StackPanel actions = new() { Orientation = Orientation.Horizontal, Visibility = Visibility.Hidden };
    private readonly List<ProgressBar> cacheBars = [];
    private readonly QuotaRetryProgress? retryProgress;
    private readonly Dictionary<string, Button> metricButtons = [];
    private readonly AccountQuota account;
    private readonly Action<AccountQuota, string>? toggleMetric;
    internal Button? MetricButton(string? key) => key is null ? null : metricButtons.GetValueOrDefault(key);
    internal bool FocusMetric(string? key) => MetricButton(key)?.Focus() == true;
    internal void ShowActionsForPreview() => actions.Visibility = Visibility.Visible;
    /// <summary>构造可读、可聚焦的额度详情行。</summary>
    public AccountRow(AccountQuota account, int index, DateTimeOffset now, TimeSpan? cacheInterval = null,
        Action<AccountQuota, QuotaResetCredit>? redeem = null, Action<AccountQuota>? clearCooldown = null,
        Action<AccountQuota, int>? editPriority = null, bool prioritySort = false, bool equalPriority = false,
        Action<AccountQuota, string>? toggleMetric = null)
    {
        AccountId = account.Id;
        this.account = account;
        this.toggleMetric = toggleMetric;
        retryProgress = account.RetryProgress;
        Padding = new Thickness(16, 12, 16, 14);
        BorderBrush = (Brush)Application.Current.FindResource("Stroke");
        BorderThickness = new Thickness(0, 0, 0, 1);
        Focusable = true;
        var error = account.Error?.StartsWith("服务返回其他周期额度", StringComparison.Ordinal) == true ? null : account.Error;
        var status = account.CacheNotice ?? error ?? (account.IsExpired(now) ? "窗口已到期 · 待刷新" : null);
        AutomationProperties.SetName(this, account.CpaUnavailable
            ? $"{account.Name}，可用额度 0%，{account.CpaRetryLabel(now)}，{status}"
            : $"{account.Name}，5小时剩余{account.FiveHourRemaining:0}%，周剩余{account.WeeklyRemaining:0}%，{status}");
        var stack = new StackPanel();
        var title = new Grid();
        var priorityText = account.CpaPriority?.ToString(System.Globalization.CultureInfo.InvariantCulture);
        title.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(priorityText is null ? 32 :
            Math.Max(54, 24 + priorityText.Length * 7)) });
        title.ColumnDefinitions.Add(new ColumnDefinition());
        title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var ordinal = new TextBlock { Name = "AccountRank", Text = equalPriority ? "=" : $"{index:00}",
            ToolTip = equalPriority ? "CPA 优先级相同，并列" : null,
            FontSize = 13, Foreground = Resource("Muted"), VerticalAlignment = VerticalAlignment.Center };
        if (equalPriority) AutomationProperties.SetName(ordinal, "CPA 优先级并列");
        title.Children.Add(ordinal);
        FrameworkElement? priorityBadge = null;
        if (account.CpaPriority is { } priority && priorityText is { } number)
        {
            if (editPriority is not null && account.CpaPriorityTarget is not null)
            {
                var badge = new DockPanel { Name = "CpaPriorityStepper", Margin = new Thickness(0, 0, 6, 0),
                    Background = Resource("Surface"), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Hidden };
                var arrows = new StackPanel();
                foreach (var step in new[] { 1, -1 })
                {
                    var higher = step > 0;
                    var next = (long)priority + step;
                    var caption = higher ? "优先级加一" : "优先级减一";
                    var glyph = new System.Windows.Shapes.Path { Width = 7, Height = 4, Stretch = Stretch.Fill,
                        Data = Geometry.Parse(higher ? "M 0,4 L 3.5,0 L 7,4 Z" : "M 0,0 L 3.5,4 L 7,0 Z"),
                        Fill = Resource("Ink"), IsHitTestVisible = false };
                    var arrow = new Button { Name = higher ? "PriorityUp" : "PriorityDown", Content = glyph,
                        MinWidth = 18, Width = 18, MinHeight = 14, Height = 14, Padding = new Thickness(0),
                        IsEnabled = next is >= int.MinValue and <= int.MaxValue, ToolTip = caption + " · 立即写入 CPA" };
                    AutomationProperties.SetName(arrow, caption);
                    arrow.Click += (_, _) => { if (arrow.IsEnabled) editPriority(account, (int)next); };
                    arrows.Children.Add(arrow);
                }
                DockPanel.SetDock(arrows, Dock.Right);
                badge.Children.Add(arrows);
                badge.Children.Add(new TextBlock { Name = "CpaPriorityValue", Text = number, FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                    ToolTip = "CPA 优先级，数值越大越优先" });
                priorityBadge = badge;
            }
            else
                priorityBadge = new TextBlock { Text = number, FontSize = 12, Foreground = Resource("Muted"),
                    ToolTip = $"CPA 优先级 {number}（只读）", VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Hidden };
            title.Children.Add(priorityBadge);
        }
        var name = new TextBlock { Text = account.Name, FontSize = 16, FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = account.Name,
            Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        var identity = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left };
        if (status is not null)
        {
            var content = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var indicator = new Border { Name = "QuotaStatus", Child = content, Background = Brushes.Transparent,
                VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(1, 6, 4, 6),
                Margin = new Thickness(0, 0, 8, 0), ToolTip = status };
            if (cacheInterval is { } interval && retryProgress is { } progress)
            {
                indicator.ToolTip = $"{status}\n第 {progress.Block}/3 格 · 每格 {interval.TotalSeconds:0} 秒";
                for (var slot = 0; slot < 3; slot++)
                {
                    var bar = new ProgressBar { Width = 11, Height = 4, Maximum = 1, Foreground = Resource("Cycle"),
                        Margin = new Thickness(0, 0, 3, 0), Focusable = false, IsHitTestVisible = false };
                    cacheBars.Add(bar);
                    content.Children.Add(bar);
                }
                UpdateCacheIndicator(now, interval);
            }
            else
                content.Children.Add(new System.Windows.Shapes.Path { Width = 12, Height = 12, Stretch = Stretch.Uniform,
                    Data = Geometry.Parse("M 6,1 L 11,10 H 1 Z M 6,4 V 6.5 M 6,8 V 8.25"),
                    Stroke = Resource(account.CachedAt is not null ? "Cycle" : "Danger"), StrokeThickness = 1.2,
                    StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                    IsHitTestVisible = false });
            AutomationProperties.SetName(indicator, status);
            DockPanel.SetDock(indicator, Dock.Right);
            identity.Children.Add(indicator);
        }
        if (ResetCreditMarks.Create(this, account, now, redeem, out var expandedMarks) is { } resetMarks)
        {
            DockPanel.SetDock(resetMarks, Dock.Right);
            identity.Children.Add(resetMarks);
        }
        identity.Children.Add(name);
        Grid.SetColumn(identity, 1);
        title.Children.Add(identity);
        var controls = new Grid();
        var plan = new TextBlock { Text = account.Plan, FontSize = 13, Foreground = Resource("Muted"),
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
        controls.Children.Add(plan);
        var canMove = !prioritySort || account.CpaPriorityTarget is not null && account.CpaPriority is not null && editPriority is not null;
        if (canMove) BuildActions(index);
        controls.Children.Add(actions);
        Grid.SetColumn(controls, 2);
        title.Children.Add(controls);
        stack.Children.Add(title);
        if (expandedMarks is not null) stack.Children.Add(expandedMarks);
        if (account.CpaFrozenModels.Count > 0)
        {
            var freeze = new DockPanel { Margin = new Thickness(32, 6, 0, 0) };
            if (clearCooldown is not null)
            {
                var button = new Button { Name = "ClearCooldown", Content = "解除冻结", MinHeight = 26,
                    FontSize = 12, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0),
                    ToolTip = "清除该账号在 CPA 的调度冷却，不消耗重置卡" };
                button.Click += (_, _) => clearCooldown(account);
                DockPanel.SetDock(button, Dock.Right);
                freeze.Children.Add(button);
            }
            freeze.Children.Add(CooldownStatus.Create(account, now));
            stack.Children.Add(freeze);
        }
        AddMetrics(stack, account, now);
        Child = stack;
        WireActions(plan, index, ordinal, priorityBadge, canMove);
    }

    internal void UpdateCacheIndicator(DateTimeOffset now, TimeSpan interval)
    {
        if (retryProgress is null) return;
        for (var i = 0; i < cacheBars.Count; i++)
            cacheBars[i].Value = retryProgress.Fraction(i + 1, now, interval);
    }

    private void AddMetrics(StackPanel stack, AccountQuota account, DateTimeOffset now)
    {
        if (account.CpaUnavailable)
        {
            var unavailable = new Grid { Margin = new Thickness(32, 10, 0, 0) };
            for (var i = 0; i < 3; i++) unavailable.ColumnDefinitions.Add(new ColumnDefinition());
            var monthly = WaterColumns.HasMonth(account);
            AddMetric(unavailable, 0, monthly ? "月剩余" : "5h 剩余", 0, monthly ? "Month" : "Five", "CPA 暂不可用", monthly ? "m" : "5h");
            if (!monthly) AddMetric(unavailable, 1, "周剩余", 0, "Week", "CPA 暂不可用", "7d");
            var retry = new StackPanel { Name = "CpaRetryStatus" };
            retry.Children.Add(new TextBlock { Text = "CPA 重试", FontSize = 13, Foreground = Resource("Muted") });
            var label = account.CpaRetryLabel(now);
            var timestamp = account.CpaRetryAt is { } at ? at.LocalDateTime.ToString("MM/dd HH:mm") : null;
            retry.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = Resource("Cycle"),
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0),
                ToolTip = timestamp is null ? null : $"CPA 重试时间：{timestamp}" });
            Grid.SetColumn(retry, monthly ? 1 : 2);
            if (monthly) Grid.SetColumnSpan(retry, 2);
            unavailable.Children.Add(retry);
            stack.Children.Add(unavailable);
            return;
        }
        if (account.FiveHourRemaining is null && account.WeeklyRemaining is null &&
            (account.AdditionalWindows.Count > 0 || WaterColumns.HasMonth(account)))
        {
            AddAdditionalMetrics(stack, account, now);
            return;
        }
        var metrics = new Grid { Margin = new Thickness(32, 10, 0, 0) };
        for (var i = 0; i < 3; i++) metrics.ColumnDefinitions.Add(new ColumnDefinition());
        AddMetric(metrics, 0, "5h 剩余", account.FiveHourRemaining, "Five", QuotaMath.Countdown(account.FiveHourReset, now), "5h");
        AddMetric(metrics, 1, "周剩余", account.WeeklyRemaining, "Week", QuotaMath.Countdown(account.WeeklyReset, now), "7d");
        AddMetric(metrics, 2, "7d 已走过", QuotaMath.WeekElapsed(account.WeeklyReset, now), "Cycle",
            account.WeeklyReset is { } reset ? $"重置 {reset.LocalDateTime:MM/dd HH:mm}" : "周期未知", "7d-time");
        stack.Children.Add(metrics);
        if (account.AdditionalWindows.Count > 0) AddAdditionalMetrics(stack, account, now);
    }

    private void AddAdditionalMetrics(StackPanel stack, AccountQuota account, DateTimeOffset now)
    {
        var metrics = new Grid { Margin = new Thickness(32, 10, 0, 0) };
        var column = 0;
        foreach (var window in account.AdditionalWindows)
        {
            var time = window.Reset is { } reset ? $"重置 {reset.LocalDateTime:MM/dd HH:mm} · {QuotaMath.Countdown(reset, now)}" : "重置时间未知";
            metrics.ColumnDefinitions.Add(new ColumnDefinition());
            AddMetric(metrics, column++, window.IsMonthly ? "月剩余" : window.Label + " 剩余",
                window.Remaining, window.IsMonthly ? "Month" : "Five", time, window.IsMonthly ? "m" : null);
        }
        if (WaterColumns.HasMonth(account))
        {
            if (!account.AdditionalWindows.Any(window => window.IsMonthly))
            {
                metrics.ColumnDefinitions.Add(new ColumnDefinition());
                AddMetric(metrics, column++, "月剩余", null, "Month", "月窗口未知", "m");
            }
            metrics.ColumnDefinitions.Add(new ColumnDefinition());
            AddMetric(metrics, column, "月已过时间", ResetCycleProgress.MonthElapsed(account, now), "Cycle", "按月额度重置周期", "m-time");
        }
        stack.Children.Add(metrics);
    }

    private void WireActions(TextBlock plan, int index, TextBlock ordinal, FrameworkElement? priorityBadge, bool canMove)
    {
        void State()
        {
            var active = IsMouseOver || IsKeyboardFocusWithin;
            actions.Visibility = active && canMove ? Visibility.Visible : Visibility.Hidden;
            plan.Visibility = active && canMove ? Visibility.Hidden : Visibility.Visible;
            if (priorityBadge is not null)
            {
                ordinal.Visibility = active ? Visibility.Hidden : Visibility.Visible;
                priorityBadge.Visibility = active ? Visibility.Visible : Visibility.Hidden;
            }
            Background = active ? new SolidColorBrush(Color.FromRgb(224, 238, 232)) : Brushes.Transparent;
        }
        MouseEnter += (_, _) => State();
        MouseLeave += (_, _) => State();
        GotKeyboardFocus += (_, _) => State();
        LostKeyboardFocus += (_, _) => State();
        PreviewKeyDown += (_, e) =>
        {
            if (!canMove || Keyboard.Modifiers != ModifierKeys.Alt || e.Key is not (Key.Up or Key.Down)) return;
            OrderRequested?.Invoke(index - 1 + (e.Key == Key.Up ? -1 : 1));
            e.Handled = true;
        };
    }

    private void BuildActions(int index)
    {
        foreach (var (label, destination, geometry) in new[] {
            ("置顶", 0, "M 2,2 H 14 M 8,14 V 5 M 4,9 L 8,5 L 12,9"),
            ("最后", int.MaxValue, "M 2,14 H 14 M 8,2 V 11 M 4,7 L 8,11 L 12,7") })
        {
            var icon = new System.Windows.Shapes.Path { Data = Geometry.Parse(geometry), Width = 16, Height = 16,
                StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round, Stretch = Stretch.Uniform };
            icon.SetBinding(System.Windows.Shapes.Shape.StrokeProperty, new System.Windows.Data.Binding("Foreground") {
                RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(Button), 1) });
            var button = new Button { Content = icon, Width = 30, Height = 28, MinWidth = 30, ToolTip = label,
                Padding = new Thickness(6, 5, 6, 5), Margin = new Thickness(2, 0, 0, 0) };
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) => OrderRequested?.Invoke(destination);
            actions.Children.Add(button);
        }
        BuildDragGrip(index);
    }

    private void BuildDragGrip(int index)
    {
        var grip = new Thumb { Width = 30, Height = 28, Margin = new Thickness(4, 0, 0, 0),
            Cursor = Cursors.SizeNS, Focusable = true, ToolTip = "按住上下拖动排序；Alt+上下键逐行移动" };
        AutomationProperties.SetName(grip, "上下拖动账号顺序");
        var factory = new FrameworkElementFactory(typeof(TextBlock));
        factory.SetValue(TextBlock.TextProperty, "↕");
        factory.SetValue(TextBlock.FontSizeProperty, 20d);
        factory.SetValue(TextBlock.BackgroundProperty, Resource("Surface"));
        factory.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
        grip.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = factory };
        var delta = 0d;
        var target = index - 1;
        var hint = new ToolTip { PlacementTarget = grip, Content = "上下拖动" };
        grip.DragStarted += (_, _) => { delta = 0; target = index - 1; SortingChanged?.Invoke(true); Opacity = 0.7; hint.IsOpen = true; };
        grip.DragDelta += (_, e) =>
        {
            delta += e.VerticalChange;
            target = Math.Clamp(index - 1 + (int)Math.Round(delta / Math.Max(1, ActualHeight)), 0, Math.Max(0, AccountCount - 1));
            hint.Content = $"松开移至第 {target + 1} 位";
        };
        grip.DragCompleted += (_, e) =>
        {
            hint.IsOpen = false; Opacity = 1; SortingChanged?.Invoke(false);
            grip.ToolTip = "按住上下拖动排序；Alt+上下键逐行移动";
            if (!e.Canceled && target != index - 1) OrderRequested?.Invoke(target);
        };
        actions.Children.Add(grip);
    }

    private void AddMetric(Grid grid, int column, string label, double? value, string color, string subtitle, string? key = null)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 0, column == 2 ? 0 : 16, 0) };
        var heading = new Grid();
        heading.ColumnDefinitions.Add(new ColumnDefinition());
        heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        heading.Children.Add(new TextBlock { Text = label, FontSize = 13, Foreground = Resource("Muted") });
        var excluded = key is not null && account.ExcludedMetrics.Contains(key);
        if (excluded) color = "Muted";
        var amount = new TextBlock { Text = value is { } number ? $"{number:0}%" : "—",
            FontSize = 14, FontFamily = new FontFamily("Bahnschrift"), Foreground = Resource(color) };
        Grid.SetColumn(amount, 1);
        heading.Children.Add(amount);
        stack.Children.Add(heading);
        var bar = new ProgressBar { Value = value ?? 0, Foreground = Resource(color), Margin = new Thickness(0, 5, 0, 7) };
        AutomationProperties.SetName(bar, $"{label}：{(value is { } percent ? $"{percent:0}%" : "未知")}");
        if (key is not null && toggleMetric is not null)
        {
            var action = excluded ? "重新计入汇总" : "从汇总排除";
            var button = new Button { Content = bar, Tag = key, ToolTip = action,
                Style = (Style)Application.Current.FindResource("QuotaMetricButton") };
            bar.IsHitTestVisible = false;
            AutomationProperties.SetName(button, $"{AutomationProperties.GetName(bar)}，{action}");
            button.Click += (_, _) => toggleMetric(account, key);
            metricButtons.TryAdd(key, button);
            stack.Children.Add(button);
        }
        else stack.Children.Add(bar);
        stack.Children.Add(new TextBlock { Text = excluded ? "不计入汇总" : subtitle, FontSize = 12, Foreground = Resource("Muted"),
            TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = subtitle });
        Grid.SetColumn(stack, column);
        grid.Children.Add(stack);
    }

    private static Brush Resource(string key) => (Brush)Application.Current.FindResource(key);
}
