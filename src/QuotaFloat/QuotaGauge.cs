using System.Globalization;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Media;
using QuotaFloat.Core;

namespace QuotaFloat;

/// <summary>32×280窄水柱，最多10组账号线，底部显示每秒速率与60秒趋势。</summary>
public sealed partial class QuotaGauge : FrameworkElement
{
    public const double AccountsTop = 48;
    public const double AccountsHeight = 144;
    public static readonly DependencyProperty LevelProperty = DependencyProperty.Register(
        nameof(Level), typeof(double), typeof(QuotaGauge), new FrameworkPropertyMetadata(0d, FrameworkPropertyMetadataOptions.AffectsRender));
    public double Level { get => (double)GetValue(LevelProperty); set => SetValue(LevelProperty, value); }
    public AccountViewport Viewport { get; } = new();
    private IReadOnlyList<AccountQuota> accounts = [];
    private DateTimeOffset now;
    private string source = "演示";
    private bool stale;
    private bool highlight;
    private string fastIndicator = "";
    public event Action? InvokeRequested;
    private static readonly Brush Ink = BrushOf("#203038");
    private static readonly Brush Muted = BrushOf("#536D76");
    private static readonly Brush Five = BrushOf("#287CBA");
    private static readonly Brush Week = BrushOf("#148568");
    private static readonly Brush Cycle = BrushOf("#B76621");
    private static readonly Brush FastBadge = BrushOf("#173947");
    private static readonly Brush FastBolt = BrushOf("#A4F5E6");
    private static readonly Brush FastBadgeText = BrushOf("#F5FFFD");

    internal void SetFastIndicator(string label)
    {
        if (fastIndicator == label) return;
        fastIndicator = label;
        UpdateFastBubbleTimer();
        InvalidateVisual();
    }

    public QuotaGauge()
    {
        Width = 32;
        Height = 280;
        Focusable = true;
        IsVisibleChanged += (_, _) => UpdateFastBubbleTimer();
        Unloaded += (_, _) => fastBubbleTimer?.Stop();
        Cursor = System.Windows.Input.Cursors.Hand;
    }

    /// <summary>更新水位并保留选中账号；额度刷新不重置滚动位置。</summary>
    public void Update(IReadOnlyList<AccountQuota> values, string label, DateTimeOffset time, bool oldData, bool animate)
    {
        var selectedId = Viewport.Selected >= 0 && Viewport.Selected < accounts.Count ? accounts[Viewport.Selected].Id : null;
        var same = selectedId is null ? -1 : values.ToList().FindIndex(a => a.Id == selectedId);
        Viewport.Reset(values.Count, same >= 0 ? same : null);
        accounts = values;
        now = time;
        source = label;
        stale = oldData;
        UpdateWater(values, time, animate);
        InvalidateVisual();
    }

    /// <summary>鼠标上下移动选中当前可见行，不展开全账号面板。</summary>
    public int SelectAt(double y)
    {
        var index = Viewport.HitTest(y, AccountsTop, AccountsHeight);
        if (index >= 0) Viewport.Select(index);
        highlight = index >= 0;
        InvalidateVisual();
        return index;
    }

    /// <summary>滚动到前后账号，超过10个时移动账号行视口。</summary>
    public int Scroll(int steps)
    {
        Viewport.Step(steps);
        highlight = Viewport.Selected >= 0;
        InvalidateVisual();
        return Viewport.Selected;
    }

    /// <summary>移出后去掉选中反馈，但保留游标和视口。</summary>
    public void ClearHighlight() { highlight = false; InvalidateVisual(); }

    public double SelectedY => Viewport.Center(Viewport.Selected, AccountsTop, AccountsHeight);

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var capsule = new Rect(1, 1, 30, 278);
        dc.DrawRoundedRectangle(new LinearGradientBrush(ColorOf("#FFFFFF"), ColorOf("#E9F1F0"), 90),
            new Pen(BrushOf("#CEDDDF"), 1), capsule, 15, 15);
        dc.PushClip(new RectangleGeometry(capsule, 15, 15));
        DrawWater(dc);
        for (var i = 0; i < 15; i++)
            dc.DrawLine(new Pen(BrushOf("#9CB5B9"), 0.7), new Point(3, 48 + i * 10), new Point(i % 5 == 0 ? 7 : 5, 48 + i * 10));
        DrawWaterLabels(dc);
        if (fastIndicator.Length == 0)
            Text(dc, stale ? "旧" : source == "演示" ? "演" : source == "CPA" ? "C" : source == "本地" ? "L" : "…", 16, 35, 8, Muted);
        else if (fastIndicator == "FAST")
        {
            dc.DrawRoundedRectangle(FastBadge, null, new Rect(2.5, 32, 27, 12), 6, 6);
            dc.PushTransform(new MatrixTransform(0.57, 0, 0, 0.57, 5.1, 34));
            dc.DrawGeometry(FastBolt, null, FastGlyph.Bolt);
            dc.Pop();
            Text(dc, "FAST", 19.8, 33, 7.5, FastBadgeText, "Bahnschrift SemiBold");
        }
        else
        {
            dc.DrawRoundedRectangle(BrushOf("#E4F2F3"), null, new Rect(3, 32, 26, 12), 6, 6);
            Text(dc, fastIndicator, 16, 33, 8, FastBadge);
        }
        DrawMeters(dc);
        DrawTraffic(dc);
        dc.DrawRoundedRectangle(Muted, null, new Rect(11, 270, 10, 2), 1, 1);
        dc.Pop();
        DrawCycleProgress(dc);
        if (IsKeyboardFocused) dc.DrawRoundedRectangle(null, new Pen(Five, 1.5), new Rect(0.5, 0.5, 31, 279), 15, 15);
    }

    private void DrawMeters(DrawingContext dc)
    {
        for (var slot = 0; slot < Viewport.VisibleCount; slot++)
        {
            var index = Viewport.Start + slot;
            var account = accounts[index];
            var y = Viewport.Center(index, AccountsTop, AccountsHeight);
            if (highlight && index == Viewport.Selected)
                dc.DrawRoundedRectangle(BrushOf("#DBECE8"), new Pen(BrushOf("#89A9AE"), 0.6),
                    new Rect(6, y - 6, 25, 12), 3, 3);
            if (WaterColumns.HasMonth(account) && account.FiveHourRemaining is null && account.WeeklyRemaining is null)
            {
                Meter(dc, WaterColumns.MonthlyRemaining(account, now), WaterMonthInk, y - 3.5);
                Meter(dc, stale ? null : ResetCycleProgress.MonthElapsed(account, now), Cycle, y + 3.5);
                continue;
            }
            Meter(dc, account.FiveHourRemaining, Five, y - 3.5);
            Meter(dc, account.WeeklyRemaining, Week, y);
            Meter(dc, QuotaMath.WeekElapsed(account.WeeklyReset, now), Cycle, y + 3.5);
        }
        if (Viewport.Start > 0) Text(dc, "↑", 16, fastIndicator.Length == 0 ? 39 : 43, 7, Muted);
        if (Viewport.Start + Viewport.VisibleCount < accounts.Count) Text(dc, "↓", 16, 190, 8, Muted);
    }

    private static void Meter(DrawingContext dc, double? value, Brush color, double y)
    {
        dc.DrawRoundedRectangle(BrushOf("#BDCFD1"), null, new Rect(9, y, 20, 1.8), 0.9, 0.9);
        if (value is { } percent)
            dc.DrawRoundedRectangle(color, null, new Rect(9, y, 20 * QuotaMath.Clamp(percent) / 100, 1.8), 0.9, 0.9);
    }

    private void Text(DrawingContext dc, string text, double x, double y, double size, Brush color, string font = "Segoe UI Variable Text")
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(font), size, color, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        dc.DrawText(formatted, new Point(x - formatted.Width / 2, y));
    }

    private static Color ColorOf(string hex) => (Color)ColorConverter.ConvertFromString(hex);
    private static Brush BrushOf(string hex) => new SolidColorBrush(ColorOf(hex));
    protected override AutomationPeer OnCreateAutomationPeer() => new GaugePeer(this);

    private sealed class GaugePeer(QuotaGauge gauge) : FrameworkElementAutomationPeer(gauge), IInvokeProvider
    {
        protected override string GetNameCore() => $"Codex额度浮窗，{gauge.source}，{gauge.accounts.Count}个账号。" +
            (gauge.fastIndicator == "FAST" ? "CPA 全局 Fast 规则已启用。" :
                gauge.fastIndicator.Length > 0 ? "CPA 部分 Fast 规则或存在冲突。" : "") + "上下键切换账号，Enter查看全部。";
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        public override object? GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Invoke ? this : base.GetPattern(patternInterface);
        public void Invoke() => gauge.Dispatcher.BeginInvoke(new Action(() => gauge.InvokeRequested?.Invoke()));
    }
}
