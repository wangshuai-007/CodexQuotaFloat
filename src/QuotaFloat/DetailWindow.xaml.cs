using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using QuotaFloat.Core;

namespace QuotaFloat;

/// <summary>最多显示10条账号详情的悬浮窗；分页不影响全体账号汇总。</summary>
public partial class DetailWindow : Window
{
    private IReadOnlyList<AccountQuota> accounts = [];
    private int page;
    private bool updating;
    private DateTimeOffset now;
    private bool sorting;
    private TimeSpan? cacheInterval;
    private bool canRedeemResets;
    public event Action<string, int>? OrderRequested;
    internal event Action<AccountQuota, QuotaResetCredit>? ResetRequested;
    internal event Action<AccountQuota>? ClearCooldownRequested;
    internal event Action<AccountQuota, int>? EditPriorityRequested;
    internal event Action<AccountQuota, string>? MetricToggleRequested;
    internal event Action<bool>? PrioritySortRequested;
    public event Action? RefreshRequested;
    public event Action? SettingsRequested;
    public event Action? CollapseRequested;
    public event Action<bool>? PinRequested;
    public event Action<bool>? TopmostRequested;
    public int VisibleAccountCount => Rows.Children.OfType<AccountRow>().Count();

    public DetailWindow()
    {
        InitializeComponent();
        Icon = (System.Windows.Media.ImageSource)FindResource("AppIcon");
        PreviewKeyDown += OnKeyDown;
    }

    /// <summary>刷新信息与错误提示，不覆盖分页位置。mode：0=5小时；1=7天；2=左5小时、右7天。</summary>
    public void Update(IReadOnlyList<AccountQuota> values, bool demo, bool topmost, bool pinned,
        string? error, bool loading, DateTimeOffset? refreshed, bool local = false,
        QuotaDisplayMode mode = QuotaDisplayMode.FiveHour, bool? windowTopmost = null, TimeSpan? cacheInterval = null,
        bool sortByPriority = false, bool writingPriority = false)
    {
        accounts = sortByPriority ? CpaPriority.Sort(values) : values;
        this.cacheInterval = demo || local ? null : cacheInterval;
        canRedeemResets = !demo && !local && !loading && error is null;
        now = DateTimeOffset.Now;
        page = Math.Clamp(page, 0, Math.Max(0, (values.Count - 1) / 10));
        var valid = UpdateWaterSummary(values, mode);
        SourceLabel.Text = $"{(demo ? "演示数据 · 未连接 CPA" : local ? "本地Codex认证 · 直接查询" : "CPA 管理额度")}   /   " +
            (refreshed is { } time ? $"更新于 {time.LocalDateTime:HH:mm:ss}" : "尚未更新");
        Notice.Text = error is not null ? error + (values.Count > 0 ? "；下方为上次快照，不代表当前额度。" : "") :
            writingPriority ? "正在保存 CPA 优先级…" :
            loading ? "正在读取额度，保留上一份数据…" :
            values.Count == 0 ? local ? "暂无本地账号额度；请检查ChatGPT登录及认证文件。" : "暂无 Codex 账号。演示账号数量可在设置中调整；CPA 模式请检查账号是否启用。" :
            values.Any(account => account.CachedAt is not null) ? "" :
            valid != values.Count ? "部分账号失败、选定窗口缺失或到期；仅有效窗口计入对应水位。" :
            demo ? "当前为假数据。百分比参考示例，邮箱已匿名化；重置时间为相对演示时间。" : "";
        NoticeBox.Visibility = Notice.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        Notice.Foreground = (System.Windows.Media.Brush)FindResource(error is null ? "Muted" : "Danger");
        RefreshButton.IsEnabled = !loading;
        RefreshButton.Content = writingPriority ? "保存中" : loading ? "读取中" : "刷新";
        Topmost = windowTopmost ?? topmost;
        updating = true;
        PrioritySort.Visibility = !demo && !local && values.Any(account => account.CpaPriority is not null)
            ? Visibility.Visible : Visibility.Collapsed;
        PrioritySort.IsChecked = sortByPriority;
        PrioritySort.IsEnabled = !writingPriority;
        TopmostToggle.IsChecked = topmost;
        PinDetails.IsChecked = pinned;
        updating = false;
        if (!sorting) RenderRows();
    }

    /// <summary>按当前工作区限制详情高度，短屏允许滚动。</summary>
    public void FitToWorkArea(Rect area)
    {
        Width = Math.Min(600, area.Width - 20);
        RowScroller.MaxHeight = Math.Max(60, area.Height - 430);
        MaxHeight = area.Height;
    }

    /// <summary>窗口出现时执行可中断淡入，尊重平台减弱动效。</summary>
    public void Reveal(bool reducedMotion)
    {
        if (!IsVisible) Show();
        if (!reducedMotion && SystemParameters.ClientAreaAnimation)
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120)));
        else
        {
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
        }
    }

    /// <summary>切换页码供按钮与自动验证共用。</summary>
    public void ChangePage(int delta)
    {
        page = Math.Clamp(page + delta, 0, Math.Max(0, (accounts.Count - 1) / 10));
        RenderRows();
        RowScroller.ScrollToTop();
    }

    /// <summary>排序完成后显示目标所在页，避免账号移动后无法看到结果。</summary>
    public void ShowOrderDestination(int destination, int count)
    {
        page = Math.Clamp(destination, 0, Math.Max(0, count - 1)) / 10;
        RowScroller.ScrollToTop();
    }

    private void RenderRows()
    {
        var focused = Rows.Children.OfType<AccountRow>().FirstOrDefault(row => row.IsKeyboardFocusWithin)?.AccountId;
        var focusedMetric = (Keyboard.FocusedElement as Button)?.Tag as string;
        Rows.Children.Clear();
        var visible = QuotaMath.Page(accounts, page);
        var prioritySort = PrioritySort.IsChecked == true;
        var ties = prioritySort ? accounts.Where(account => account.CpaPriority.HasValue)
            .GroupBy(account => account.CpaPriority!.Value).Where(group => group.Skip(1).Any())
            .Select(group => group.Key).ToHashSet() : [];
        for (var i = 0; i < visible.Count; i++)
        {
            var row = new AccountRow(visible[i], page * 10 + i + 1, now, cacheInterval, canRedeemResets ? ResetRequested : null,
                canRedeemResets ? ClearCooldownRequested : null, canRedeemResets ? EditPriorityRequested : null,
                prioritySort, visible[i].CpaPriority is { } priority && ties.Contains(priority), MetricToggleRequested);
            row.OrderRequested += destination => OrderRequested?.Invoke(row.AccountId, destination);
            row.SortingChanged += active => sorting = active;
            row.AccountCount = accounts.Count;
            Rows.Children.Add(row);
            if (row.AccountId == focused && !row.FocusMetric(focusedMetric)) row.Focus();
        }
        PageLabel.Text = $"{page + 1} / {Math.Max(1, (accounts.Count + 9) / 10)}";
        Previous.IsEnabled = page > 0;
        Next.IsEnabled = (page + 1) * 10 < accounts.Count;
    }

    internal void UpdateCacheIndicators(DateTimeOffset time)
    {
        if (!IsVisible || cacheInterval is not { } interval) return;
        foreach (var row in Rows.Children.OfType<AccountRow>()) row.UpdateCacheIndicator(time, interval);
    }

    internal void SetPriorityFeedback(string? message)
    {
        PriorityFeedback.Text = message ?? "";
        PriorityFeedback.Visibility = message is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>仅展示Token/s及最近60秒Token累计；未知不显示为零。</summary>
    public void SetTraffic(TrafficSnapshot value, bool demo)
    {
        TrafficLabel.Text = value.Tokens is null ? "流量未接入 · " + (value.Error ?? "等待只读统计快照") :
            $"{(demo ? "演示流量" : value.SourceLabel)} · 60秒平均 Token/s {value.AverageTokenRateLabel}\n" +
            $"最近60秒 {value.TokenLabel} Token" +
            (value.AverageTokensPerSecond is null ? " · " + value.AverageRateNotice : "");
        TrafficLabel.ToolTip = value.UpdatedAt is { } time ? $"截至 {time.LocalDateTime:HH:mm:ss}；每秒独立取快照；最近60秒已完成请求Token总量÷60，不代表生成中的速度。趋势每5秒一格。" : value.Error;
    }

    private void PinChanged(object sender, RoutedEventArgs e) { if (!updating) PinRequested?.Invoke(PinDetails.IsChecked == true); }
    private void PrioritySortChanged(object sender, RoutedEventArgs e)
    {
        if (!updating) PrioritySortRequested?.Invoke(PrioritySort.IsChecked == true);
    }
    private void TopmostChanged(object sender, RoutedEventArgs e) { if (!updating) TopmostRequested?.Invoke(TopmostToggle.IsChecked == true); }
    private void RefreshClicked(object sender, RoutedEventArgs e) => RefreshRequested?.Invoke();
    private void SettingsClicked(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke();
    private void CollapseClicked(object sender, RoutedEventArgs e) => CollapseRequested?.Invoke();
    private void PreviousClicked(object sender, RoutedEventArgs e) => ChangePage(-1);
    private void NextClicked(object sender, RoutedEventArgs e) => ChangePage(1);

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { CollapseRequested?.Invoke(); e.Handled = true; }
        if (e.Key == Key.F5) { RefreshRequested?.Invoke(); e.Handled = true; }
        if (e.Key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Control)
        { SettingsRequested?.Invoke(); e.Handled = true; }
    }
}
