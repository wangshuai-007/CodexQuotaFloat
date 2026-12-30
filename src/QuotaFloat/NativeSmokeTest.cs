using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace QuotaFloat;

public partial class MainWindow
{
    /// <summary>验证真实窗口与鼠标/滚轮事件路径，不保存设置、不访问网络。</summary>
    internal async Task RunSmokeTestAsync(string output)
    {
        var checks = new List<string>();
        ShowActivated = false;
        Show();
        await Task.Delay(400);
        Check(session.Accounts.Count == 3 && session.Error is null, "启动并读取3个演示账号", checks);
        Check(Width == 48 && Height == 296 && Gauge.Width == 32, "窄浮窗尺寸48×296，水柱宽32", checks);
        Check(Icon is not null && details.Icon is not null && peek.Icon is not null, "三个窗口使用应用图标", checks);
        Check(traffic.Snapshot.Tokens > 0 && traffic.Snapshot.Requests == 18, "演示最近60秒流量已显示", checks);
        await CheckDesktopRecoveryAsync(checks);
        foreach (var mode in Enum.GetValues<QuotaFloat.Core.QuotaDisplayMode>())
        {
            settings.QuotaDisplay = mode;
            settings.ReducedMotion = true;
            UpdateViews();
            Check(Gauge.DisplayMode == mode && Math.Abs(Gauge.Level - 280d / 3) < 0.001 && Gauge.WeeklyLevel == 69,
                $"设置立即应用独立5h/7天水位：{mode}", checks);
        }
        await CheckHoverAsync(checks);
        var menuChecks = new List<string>();
        Directory.CreateDirectory(output);
        await CheckContextMenuAsync(menuChecks, output);
        await CheckSystemMenuAsync(menuChecks);
        File.WriteAllLines(Path.Combine(output, "menu-checks.txt"), menuChecks, new UTF8Encoding(false));
        checks.AddRange(menuChecks);
        await CheckTrafficHoverAsync(checks);
        await CheckWaterHoverAsync(checks);
        await CheckScrollAsync(checks);
        await CheckPanelsAsync(checks);
        await CheckSortingAndTrafficAsync(checks);
        await CheckTrafficCadenceAsync(checks);
        await CheckMonitorsAsync(checks);
        await CheckCodexFollowAsync(checks);
        File.WriteAllLines(Path.Combine(output, "native-checks.txt"), checks.Append(
            "限制：真实窗口与实际显示器事件路径验证，包括跨屏定位；未进行系统物理鼠标操作或人工验收。"), new UTF8Encoding(false));
        Close();
    }

    private async Task CheckContextMenuAsync(List<string> checks, string output)
    {
        ShowPeekAt(50);
        Check(peek.IsVisible && IsNativeTopmost(peek), "右键前悬停提示正常置顶", checks);
        menu.PlacementTarget = Gauge;
        // 演示离线呈现已开启的 Fast 项，不访问服务器。
        fastStatus = new(true, true, false, false);
        ShowFastStatus();
        fastMenu.Visibility = Visibility.Visible;
        fastMenu.IsEnabled = true;
        menu.IsOpen = true;
        await Task.Delay(120);
        ShowPeekAt(230);
        UpdateViews();
        var menuHandle = ((HwndSource)PresentationSource.FromVisual(menu)).Handle;
        Check(menuHasPriority && menu.IsOpen && !peek.IsVisible && !IsNativeTopmost(this) &&
            !IsNativeTopmost(details) && ClientAttachment.IsAbove(menuHandle, new WindowInteropHelper(this).Handle),
            "右键菜单实际位于浮窗之上，刷新和悬停不抢层级", checks);
        var actions = menu.Items.OfType<System.Windows.Controls.MenuItem>().ToArray();
        var center = new Point(menu.ActualWidth / 2, menu.ActualHeight / 2);
        Vector Offset(System.Windows.Controls.MenuItem item) =>
            item.TranslatePoint(new Point(item.ActualWidth / 2, item.ActualHeight / 2), menu) - center;
        Check(actions.Length == 9 && actions.All(item => item.Header is System.Windows.Shapes.Path &&
            item.ToolTip is System.Windows.Controls.TextBlock { Text.Length: > 0 } tip &&
            System.Windows.Automation.AutomationProperties.GetName(item) == tip.Text) &&
            fastMenu.IsChecked && Math.Abs(menu.ActualWidth - 140) < 2 && Math.Abs(menu.ActualHeight - 140) < 2 &&
            actions.Take(8).All(item => Offset(item).Length is > 44 and < 48 && item.ActualWidth >= 32) &&
            Enumerable.Range(0, 8).All(i => (Offset(actions[i]) - Offset(actions[(i + 1) % 8])).Length > 33) &&
            actions[^1].ToolTip is System.Windows.Controls.TextBlock { Text: "退出浮窗" } &&
            Offset(actions[^1]).Length < 2,
            "轮盘八个功能围绕圆心退出；保留说明、选中和辅助名称", checks);
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(menu.ActualWidth),
            (int)Math.Ceiling(menu.ActualHeight), 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(menu);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using (var stream = File.Create(Path.Combine(output, "icon-menu.png"))) encoder.Save(stream);
        fastMenu.Visibility = Visibility.Collapsed;
        menu.UpdateLayout();
        Check(Offset(actions[^1]).Length < 2 &&
            actions.Take(8).Where(item => item.IsVisible).All(item => Offset(item).Length is > 44 and < 48),
            "Fast 不可用时其余七个功能保持环形，退出仍在圆心", checks);
        menu.IsOpen = false;
        ResetFastStatus();
        for (var attempt = 0; menuHasPriority && attempt < 20; attempt++) await Task.Delay(50);
        ShowPeekAt(50);
        Check(!menuHasPriority && IsNativeTopmost(this) && peek.IsVisible && IsNativeTopmost(peek),
            "关闭右键菜单恢复原有置顶和悬停", checks);
    }

    private async Task CheckHoverAsync(List<string> checks)
    {
        ShowPeekAt(50);
        await Task.Delay(120);
        Check(peek.IsVisible && !details.IsVisible && peek.AccountId == "demo-01", "上段仅显示第一账号小卡，不打开全部", checks);
        Check(peek.Width == 304 && peek.ActualHeight < 230, "单账号卡宽304、高度小于230", checks);
        ShowPeekAt(120);
        Check(peek.AccountId == "demo-02" && !details.IsVisible, "上下移动切换第二账号", checks);
        ShowPeekAt(190);
        Check(peek.AccountId == "demo-03", "下段切换第三账号", checks);
        ShowPeekAt(50);
        GaugeWheel(this, new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -60) { RoutedEvent = Mouse.PreviewMouseWheelEvent });
        Check(peek.AccountId == "demo-01", "高精度滚轮半格不误切换", checks);
        GaugeWheel(this, new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -60) { RoutedEvent = Mouse.PreviewMouseWheelEvent });
        Check(peek.AccountId == "demo-02", "累积滚轮事件切换下一账号", checks);
        Check(peek.Owner == this && IsNativeTopmost(this) && IsNativeTopmost(peek), "小卡Owner和原生置顶标志正确", checks);
        SetTopmost(false);
        await Task.Delay(60);
        Check(!IsNativeTopmost(this) && IsNativeTopmost(peek), "主浮窗关闭置顶时悬停提示仍置顶", checks);
        SetTopmost(true);
    }

    private async Task CheckScrollAsync(List<string> checks)
    {
        settings.DemoCount = 12;
        session.Configure(settings, "");
        await session.RefreshAsync();
        ShowPeekAt(50);
        ScrollAccounts(11);
        Check(Gauge.Viewport.Selected == 11 && Gauge.Viewport.Start == 2 &&
            Gauge.Viewport.VisibleCount == 10 && peek.AccountId == "demo-12", "超过10账号可滚到第十二账号", checks);
        ShowPeekAt(50);
        Check(peek.AccountId == "demo-03", "滚动后上段对应当前视口第三账号", checks);
        var selectedId = peek.AccountId;
        await session.RefreshAsync();
        Check(peek.AccountId == selectedId && Gauge.Viewport.Start == 2, "刷新保留已查看账号和滚动位置", checks);
        Check(!details.IsVisible, "移动/滚轮/刷新均不会打开全部列表", checks);
    }

    private async Task CheckPanelsAsync(List<string> checks)
    {
        var area = ScreenPlacement.WorkArea(this);
        Left = area.Right - Width; Top = area.Top + 100;
        PositionPeek();
        await Task.Delay(60);
        Check(peek.Left < Left && area.Contains(new Rect(peek.Left, peek.Top, peek.ActualWidth, peek.ActualHeight)),
            "右侧小卡向屏幕内展开且不越界", checks);
        ClickGauge();
        await Task.Delay(100);
        Check(details.IsVisible && !peek.IsVisible && details.VisibleAccountCount == 10 && pinned,
            "点击才展示全账号列表并固定", checks);
        ShowPeekAt(190);
        Check(!peek.IsVisible && details.IsVisible, "点击后的全部面板不被悬停小卡覆盖", checks);
        Check(IsNativeTopmost(details), "全账号面板置顶", checks);
        ClickGauge();
        Check(!details.IsVisible && !peek.IsVisible && !pinned, "再次点击关闭全部面板", checks);
        ShowPeekAt(120);
        RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(this), Environment.TickCount, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
        Check(!details.IsVisible && !peek.IsVisible, "Escape关闭单账号小卡和全部面板", checks);
    }

    private void ClickGauge()
    {
        var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
            { RoutedEvent = Mouse.MouseDownEvent };
        GaugePressed(this, click);
        GaugeReleased(this, click);
    }

    private static bool IsNativeTopmost(Window window) =>
        (GetWindowLong(new WindowInteropHelper(window).Handle, -20) & 0x00000008) != 0;

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr handle, int index);

    private static void Check(bool condition, string name, List<string> report)
    {
        if (!condition) throw new InvalidOperationException("原生验证失败：" + name);
        report.Add("通过：" + name);
    }
}
