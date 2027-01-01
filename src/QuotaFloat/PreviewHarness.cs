using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using QuotaFloat.Core;

namespace QuotaFloat;

/// <summary>用应用真实WPF组件离线渲染预览；不冒充实屏鼠标或多显示器测试。</summary>
public static class PreviewHarness
{
    /// <summary>导出演示、十账号、分页、空数据和失败状态，并验证窗口几何及属性。</summary>
    public static async Task RunAsync(string output)
    {
        Directory.CreateDirectory(output);
        var report = new List<string>();
        IconPreview.Run(output, report);
        var now = DateTimeOffset.Now;
        foreach (var count in new[] { 3, 10, 12, 0 })
        {
            var accounts = await new DemoQuotaSource(count).ReadAsync(default);
            var details = new DetailWindow();
            details.FitToWorkArea(new Rect(0, 0, 1600, count >= 10 ? 1700 : 1000));
            details.Update(accounts, true, true, false, null, false, now);
            details.SetTraffic(new TrafficSnapshot(4310, 18, [], now), true);
            Assert(details.VisibleAccountCount == Math.Min(10, count), $"详情最多10行：{count}账号", report);
            Assert(details.Topmost, "置顶属性打开", report);
            details.Topmost = false;
            Assert(!details.Topmost, "置顶属性关闭", report);
            SaveScene(details, accounts, $"preview-{count}.png", output, null);
            if (count == 3)
            {
                foreach (var row in details.Rows.Children.OfType<AccountRow>()) row.ShowActionsForPreview();
                SaveScene(details, accounts, "preview-sort.png", output, null);
            }
            if (count == 12)
            {
                details.ChangePage(1);
                Assert(details.VisibleAccountCount == 2, "12账号第二页2行", report);
                SaveScene(details, accounts, "preview-page2.png", output, null);
            }
            details.Close();
        }
        var three = await new DemoQuotaSource().ReadAsync(default);
        three = three.Select((account, i) => i == 0 ? account with
        {
            ResetCredits = new[] { 10, 8, 1, 4 }.Select(days => new QuotaResetCredit($"demo-{days}", now.AddDays(days))).ToArray()
        } : account).ToArray();
        var normalPreview = new DetailWindow();
        normalPreview.Update(three, false, false, false, null, false, now);
        Assert(normalPreview.NoticeBox.Visibility == Visibility.Collapsed, "额度正常时不显示顶部说明条", report);
        SaveScene(normalPreview, three, "preview-cpa-normal.png", output, null);
        normalPreview.Close();
        var cachePreview = new DetailWindow();
        string? selectedCredit = null;
        cachePreview.ResetRequested += (_, card) => selectedCredit = card.Id;
        var cached = three.Select((account, index) => index == 0 ? account with
        {
            CachedAt = now.AddMinutes(-2), TransientFailure = "CPA HTTP 502",
            ResetCredits = Enumerable.Range(1, 12).Reverse().Select(days =>
                new QuotaResetCredit($"demo-{days}", now.AddDays(days).AddHours(1))).ToArray(),
            RetryProgress = new(2, now.AddSeconds(-30))
        } : index == 2 ? account with
        {
            FiveHourRemaining = null, WeeklyRemaining = null, FiveHourReset = null, WeeklyReset = null,
            Error = "CPA HTTP 503"
        } : account).ToArray();
        cachePreview.Update(cached, false, false, false, null, false, now, cacheInterval: TimeSpan.FromMinutes(1));
        Assert(cachePreview.NoticeBox.Visibility == Visibility.Collapsed, "缓存状态不显示顶部提示条", report);
        var cacheRows = cachePreview.Rows.Children.OfType<AccountRow>().ToArray();
        var resetMarks = (WrapPanel)LogicalTreeHelper.FindLogicalNode(cacheRows[0], "ResetCards");
        var firstMark = (Button)resetMarks.Children[0];
        var extraMarks = (WrapPanel)LogicalTreeHelper.FindLogicalNode(cacheRows[0], "ExtraResetCards");
        Assert(resetMarks.Children.OfType<Button>().Count() == 3 && extraMarks.Visibility == Visibility.Collapsed &&
            resetMarks.Children[3] is TextBlock { Text: "+9" }, "账号行默认显示最早到期的三张卡", report);
        var nearest = cached[0].ResetCredits[^1];
        Assert(firstMark.ToolTip is string hint && hint.StartsWith("1天 ", StringComparison.Ordinal) &&
            hint.EndsWith(ResetCreditMarks.Expiry(nearest), StringComparison.Ordinal) && hint.Count(ch => ch == '\n') == 1,
            "标记提示只显示本卡倒计时和到期时间", report);
        resetMarks.RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseEnterEvent });
        Assert(extraMarks.Visibility == Visibility.Visible && extraMarks.Children.OfType<Button>().Count() == 7 &&
            extraMarks.Children[7] is TextBlock { Text: "+2" }, "悬停展开至多十张卡", report);
        bool UsesColor(object glyph, string key) => glyph is System.Windows.Shapes.Path icon &&
            Equals(icon.Stroke, Application.Current.FindResource(key));
        Assert(UsesColor(firstMark.Content, "Danger") &&
            UsesColor(((Button)resetMarks.Children[2]).Content, "Cycle") &&
            UsesColor(((Button)extraMarks.Children[3]).Content, "Week"), "列表的默认和展开重置标记按剩余时间着色", report);
        ((Button)extraMarks.Children[6]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(selectedCredit == "demo-10", "展开后的标记可准确选中对应卡", report);
        SaveScene(cachePreview, cached, "preview-reset-expanded.png", output, null);
        cacheRows[0].RaiseEvent(new MouseEventArgs(Mouse.PrimaryDevice, 0) { RoutedEvent = Mouse.MouseLeaveEvent });
        Assert(extraMarks.Visibility == Visibility.Collapsed, "移出账号行恢复三张卡", report);
        var resetPeek = new AccountPeekWindow();
        resetPeek.Update(three[0], 0, three.Count, false, null, false);
        Assert(LogicalTreeHelper.FindLogicalNode(resetPeek, "ResetCountMarks") is StackPanel { IsHitTestVisible: false } countMarks &&
            countMarks.Children.OfType<System.Windows.Shapes.Path>().Count() == 3 &&
            countMarks.Children[3] is TextBlock { Text: "+1" } &&
            UsesColor(countMarks.Children[0], "Danger") && UsesColor(countMarks.Children[1], "Cycle") &&
            UsesColor(countMarks.Children[2], "Week"), "悬停小窗按到期顺序显示三枚彩色只读标记和超出的张数", report);
        var boundaryMarks = ResetCreditMarks.CreateCountMarks(three[0] with
        {
            ResetCredits = [new(null, null), new("seven", now.AddDays(7)), new("three", now.AddDays(3))]
        }, now)!;
        Assert(UsesColor(boundaryMarks.Children[0], "Danger") && UsesColor(boundaryMarks.Children[1], "Week") &&
            UsesColor(boundaryMarks.Children[2], "Muted"), "恰好三天为红色，恰好七天为绿色，未知为灰色", report);
        resetPeek.Update(three[1], 1, three.Count, false, null, false);
        Assert(LogicalTreeHelper.FindLogicalNode(resetPeek, "ResetCountMarks") is null, "没有可用重置卡时不显示标记", report);
        resetPeek.Close();
        HoverPreview.SaveResetCards(three, output);
        var active = (Border?)LogicalTreeHelper.FindLogicalNode(cacheRows[0], "QuotaStatus");
        var missing = (Border?)LogicalTreeHelper.FindLogicalNode(cacheRows[2], "QuotaStatus");
        Assert(LogicalTreeHelper.FindLogicalNode(cacheRows[1], "QuotaStatus") is null, "正常账号不占用状态标记位置", report);
        Assert(active?.Child is StackPanel bars && bars.Children.OfType<ProgressBar>().Count() == 3 &&
            active.Background == Brushes.Transparent && active.ToolTip is string cause && cause.Contains("CPA HTTP 502") &&
            cause.Contains("沿用"), "沿用缓存时显示三格，悬停区可命中并提供原因和取样时间", report);
        Assert(missing?.Child is StackPanel icon && icon.Children[0] is System.Windows.Shapes.Path &&
            Equals(missing.ToolTip, "CPA HTTP 503"), "无缓存错误只显示警示图标，原因仅在悬停提示", report);
        SaveScene(cachePreview, cached, "preview-cache-blocks.png", output, null);
        var unavailable = three[0] with
        {
            FiveHourRemaining = null, WeeklyRemaining = null, FiveHourReset = null, WeeklyReset = null,
            Error = "CPA 标记账号不可用", CpaUnavailable = true, CpaRetryAt = now.AddHours(2).AddMinutes(20)
        };
        cachePreview.Update([unavailable], false, false, false, null, false, now);
        var unavailableRow = cachePreview.Rows.Children.OfType<AccountRow>().Single();
        var unavailableMarks = (WrapPanel)LogicalTreeHelper.FindLogicalNode(unavailableRow, "ResetCards");
        ((Button)unavailableMarks.Children[0]).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(selectedCredit == "demo-1" && LogicalTreeHelper.FindLogicalNode(unavailableRow, "QuotaStatus") is Border
            { ToolTip: "CPA 标记账号不可用" }, "不可用账号保留警示，仍可选择其重置卡", report);
        Assert(LogicalTreeHelper.FindLogicalNode(unavailableRow, "CpaRetryStatus") is StackPanel retry &&
            retry.Children[1] is TextBlock time && time.Text.StartsWith("2小时", StringComparison.Ordinal) &&
            System.Windows.Automation.AutomationProperties.GetName(unavailableRow).Contains("可用额度 0%"),
            "不可用账号显示 0% 和独立重试倒计时", report);
        var unavailablePeek = new AccountPeekWindow();
        unavailablePeek.Update(unavailable, 0, 1, false, null, false);
        Assert(LogicalTreeHelper.FindLogicalNode(unavailablePeek, "CpaRetryStatus") is TextBlock peekRetry &&
            peekRetry.Text.StartsWith("CPA 重试 · 2小时", StringComparison.Ordinal), "单账号悬停窗显示 CPA 重试倒计时", report);
        unavailablePeek.Close();
        SaveScene(cachePreview, [unavailable], "preview-reset-unavailable.png", output, null);
        cachePreview.Close();
        var freezeWindow = new DetailWindow();
        var frozen = three[0] with { CpaFrozenModels = [new("gpt-frozen", now.AddHours(2))] };
        string? clearTarget = null;
        freezeWindow.ClearCooldownRequested += account => clearTarget = account.Id;
        freezeWindow.Update([frozen, three[1]], false, false, false, null, false, now);
        var freezeRows = freezeWindow.Rows.Children.OfType<AccountRow>().ToArray();
        Assert(LogicalTreeHelper.FindLogicalNode(freezeRows[0], "ModelCooldownStatus") is TextBlock
            { Text: "模型冻结 · gpt-frozen", ToolTip: string modelHint } && modelHint.Contains("小时") &&
            LogicalTreeHelper.FindLogicalNode(freezeRows[1], "ClearCooldown") is null, "只在冻结账号显示受影响模型和重试时间", report);
        var clear = (Button)LogicalTreeHelper.FindLogicalNode(freezeRows[0], "ClearCooldown");
        clear.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(clearTarget == frozen.Id, "解除冻结操作绑定当前账号", report);
        SaveScene(freezeWindow, [frozen, three[1]], "preview-cpa-model-cooldown.png", output, null);
        freezeWindow.Close();
        var priorityWindow = new DetailWindow();
        var priorityAccounts = three.Select((account, index) => account with
            { CpaPriority = index == 2 ? 10 : 5, CpaPriorityTarget = $"demo-{index}.json" }).ToArray();
        (string Id, int Value) edit = default;
        priorityWindow.EditPriorityRequested += (account, value) => edit = (account.Id, value);
        priorityWindow.Update(priorityAccounts, false, false, false, null, false, now, sortByPriority: true);
        var priorityRows = priorityWindow.Rows.Children.OfType<AccountRow>().ToArray();
        string Rank(AccountRow row) => ((TextBlock)LogicalTreeHelper.FindLogicalNode(row, "AccountRank")).Text;
        Assert(priorityRows.Select(Rank).SequenceEqual(["01", "=", "="]), "相同 CPA 优先级显示并列符号", report);
        var stepper = (DockPanel)LogicalTreeHelper.FindLogicalNode(priorityRows[0], "CpaPriorityStepper");
        var number = (TextBlock)LogicalTreeHelper.FindLogicalNode(stepper, "CpaPriorityValue");
        Assert(priorityWindow.PrioritySort.IsChecked == true && priorityRows[0].AccountId == priorityAccounts[2].Id &&
            stepper.Visibility == Visibility.Hidden && number.Text == "10", "CPA 优先级排序开关启用后按降序排列，数字默认隐藏", report);
        stepper.Visibility = Visibility.Visible;
        var up = (Button)LogicalTreeHelper.FindLogicalNode(stepper, "PriorityUp");
        var down = (Button)LogicalTreeHelper.FindLogicalNode(stepper, "PriorityDown");
        up.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(edit == (priorityAccounts[2].Id, 11) && number.Text == "10", "行内上箭头写入加一，显示等待服务端读回", report);
        down.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert(edit == (priorityAccounts[2].Id, 9), "行内下箭头为对应账号减一", report);
        var maxRow = new AccountRow(priorityAccounts[2] with { CpaPriority = int.MaxValue }, 1, now, editPriority: (_, _) => { });
        Assert(LogicalTreeHelper.FindLogicalNode(maxRow, "PriorityUp") is Button { IsEnabled: false } &&
            LogicalTreeHelper.FindLogicalNode(maxRow, "PriorityDown") is Button { IsEnabled: true }, "优先级步进不会溢出", report);
        priorityWindow.SetPriorityFeedback("CPA 拒绝修改");
        Assert(priorityWindow.PriorityFeedback.Visibility == Visibility.Visible, "写入失败使用列表内提示而不是弹窗", report);
        priorityWindow.SetPriorityFeedback(null);
        SaveScene(priorityWindow, priorityAccounts, "preview-cpa-priority.png", output, null);
        priorityWindow.Update(priorityAccounts, false, false, false, null, false, now);
        Assert(priorityWindow.Rows.Children.OfType<AccountRow>().Select(Rank).SequenceEqual(["01", "02", "03"]),
            "本地排序保留顺序编号", report);
        var pagedTies = (await new DemoQuotaSource(12).ReadAsync(default))
            .Select((account, index) => account with { CpaPriority = index == 10 ? -9 : -index }).ToArray();
        priorityWindow.Update(pagedTies, false, false, false, null, false, now, sortByPriority: true);
        Assert(Rank(priorityWindow.Rows.Children.OfType<AccountRow>().Last()) == "=", "第一页末尾识别跨页并列", report);
        priorityWindow.ChangePage(1);
        Assert(Rank(priorityWindow.Rows.Children.OfType<AccountRow>().First()) == "=", "下一页开头识别跨页并列", report);
        priorityWindow.Close();
        var errorWindow = new DetailWindow();
        errorWindow.Update(three, false, false, false, "无法连接 CPA · 请检查地址和网络", false, now);
        Assert(errorWindow.NoticeBox.Visibility == Visibility.Visible, "全局连接失败仍显示顶部提示条", report);
        SaveScene(errorWindow, three, "preview-error.png", output, "连接失败");
        errorWindow.Close();
        var loadingWindow = new DetailWindow();
        loadingWindow.Update(three, false, false, false, null, true, now);
        SaveScene(loadingWindow, three, "preview-loading.png", output, "读取中");
        loadingWindow.Close();
        var compact = new DetailWindow();
        var ten = await new DemoQuotaSource(10).ReadAsync(default);
        compact.FitToWorkArea(new Rect(0, 0, 1280, 720));
        compact.Update(ten, true, true, false, null, false, now);
        var compactPanel = (FrameworkElement)compact.Content;
        compactPanel.Measure(new Size(600, 2000));
        Assert(compactPanel.DesiredSize.Height <= 720, "720像素工作区详情不裁切底部操作", report);
        SaveScene(compact, ten, "preview-compact10.png", output, null);
        compact.Close();
        await HoverPreview.RunAsync(output, report);
        LocalAuthPreview.Run(output, report);
        HookStatusPreview.Run(output, report);
        await WaterDisplayPreview.RunAsync(output, report);
        MonthlyWaterPreview.Run(output, report);
        LocalTrafficPreview.Run(output, report);
        await LocalTrafficPreview.CheckInterruptedTrafficAsync(report);
        AboutPreview.Run(output, report);
        WaterDesignPreview.Run(output, report);
        await WaterPeekPreview.RunAsync(output, report);
        TrafficRatePreview.Run(output, report);
        TrafficPeekPreview.Run(output, report);
        KeeperPreview.Run(output, report);
        await MainWindow.CheckFastTimerAsync(report);
        CodexFollowPreview.Run(report);
        await MainWindow.CheckBlockedClientProbeAsync(report);
        using (var recovery = new QuotaSession(new AppSettings { UseDemo = true }, ""))
        {
            await recovery.RefreshAsync();
            var previous = recovery.Accounts;
            recovery.ResetAfterResume();
            Assert(ReferenceEquals(previous, recovery.Accounts), "模拟唤醒保留额度快照", report);
            await recovery.RefreshAsync();
            Assert(!ReferenceEquals(previous, recovery.Accounts) && !recovery.Loading && recovery.Error is null,
                "模拟唤醒重新刷新额度", report);
        }
        CheckGeometry(report);
        File.WriteAllLines(Path.Combine(output, "ui-checks.txt"), report.Append(
            "限制：离线WPF渲染及属性/几何验证，不替代真实鼠标悬停、系统置顶或多屏混合DPI人工验收。"), new UTF8Encoding(false));
    }

    private static void CheckGeometry(List<string> report)
    {
        var area = new Rect(-1920, 0, 1920, 1040);
        var snapped = ScreenPlacement.Snap(area, 112, 320, -1911, 450);
        Assert(snapped.X == area.Left, "负坐标屏幕左侧吸附", report);
        snapped = ScreenPlacement.Snap(area, 112, 320, -118, 450);
        Assert(snapped.X == -112, "右侧吸附", report);
        snapped = ScreenPlacement.Snap(area, 112, 320, -800, 10);
        Assert(snapped.Y == 0, "上侧吸附", report);
        snapped = ScreenPlacement.Snap(area, 112, 320, -800, 710);
        Assert(snapped.Y == 720, "下侧吸附", report);
        var left = ScreenPlacement.Detail(area, new Rect(-1920, 100, 112, 320), 600, 650);
        Assert(left.X > -1920 && area.Contains(new Rect(left.X, left.Y, 600, 650)), "左边停靠向内展开", report);
        var right = ScreenPlacement.Detail(area, new Rect(-112, 800, 112, 320), 600, 650);
        Assert(right.X < -112 && area.Contains(new Rect(right.X, right.Y, 600, 650)), "右边停靠向内展开且不越任务栏", report);
        var clamped = ScreenPlacement.Clamp(area, 112, 320, 100, 2000);
        Assert(clamped.X == -112 && clamped.Y == 720, "越界位置限制", report);
    }

    private static void SaveScene(DetailWindow details, IReadOnlyList<AccountQuota> accounts, string file, string output, string? state)
    {
        var panel = (FrameworkElement)details.Content;
        details.Content = null;
        panel.Width = details.Width;
        panel.Measure(new Size(details.Width, 2000));
        var height = panel.DesiredSize.Height;
        var root = new Canvas { Width = 792, Height = Math.Max(430, height + 100),
            Background = new LinearGradientBrush(Color.FromRgb(231, 238, 235), Color.FromRgb(247, 245, 239), 35) };
        var title = new TextBlock { Text = "Codex 额度浮窗 / 原生 WPF 演示", FontSize = 15,
            Foreground = new SolidColorBrush(Color.FromRgb(78, 98, 99)) };
        Canvas.SetLeft(title, 28); Canvas.SetTop(title, 24); root.Children.Add(title);
        var gauge = new QuotaGauge();
        gauge.Update(accounts, state ?? "演示", DateTimeOffset.Now, state == "连接失败", false);
        if (state is null) gauge.SetTraffic(new TrafficSnapshot(4310, 18, [0, 320, 170, 650, 120, 0, 930, 440, 170, 780, 220, 510], DateTimeOffset.Now));
        Canvas.SetLeft(gauge, 30); Canvas.SetTop(gauge, 100); root.Children.Add(gauge);
        Canvas.SetLeft(panel, 158); Canvas.SetTop(panel, 58); root.Children.Add(panel);
        root.Measure(new Size(root.Width, root.Height));
        root.Arrange(new Rect(0, 0, root.Width, root.Height));
        root.UpdateLayout();
        var image = new RenderTargetBitmap((int)Math.Ceiling(root.Width * 1.5), (int)Math.Ceiling(root.Height * 1.5),
            144, 144, PixelFormats.Pbgra32);
        image.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = File.Create(Path.Combine(output, file));
        encoder.Save(stream);
        root.Children.Remove(panel);
        details.Content = panel;
    }

    private static void Assert(bool condition, string label, List<string> report)
    {
        if (!condition) throw new InvalidOperationException("UI验证失败：" + label);
        report.Add("通过：" + label);
    }
}
