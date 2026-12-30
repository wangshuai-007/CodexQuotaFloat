using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using QuotaFloat.Core;

namespace QuotaFloat;

/// <summary>原生浮窗交互协调：拖动、边缘吸附、悬停桥接、置顶和退出。</summary>
public partial class MainWindow : Window
{
    private AppSettings settings;
    private readonly bool persistSettings;
    private string managementKey;
    private readonly QuotaSession session;
    private readonly TrafficSession traffic;
    private System.Drawing.Icon? trayIcon;
    private IReadOnlyList<AccountQuota> DisplayAccounts = [];
    private readonly DetailWindow details = new();
    private readonly AccountPeekWindow peek = new();
    private int wheelRemainder;
    private readonly DispatcherTimer hoverTimer = new() { Interval = TimeSpan.FromMilliseconds(330) };
    private readonly DispatcherTimer refreshTimer = new();
    private readonly DispatcherTimer trafficTimer = new();
    private readonly DispatcherTimer trafficDisplayTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer clockTimer = new() { Interval = TimeSpan.FromMinutes(1) };
    private readonly System.Windows.Forms.NotifyIcon tray = new();
    private Point? pressStart;
    private bool pinned;
    private bool dragging;
    private bool settingsOpen;
    private bool trayMenuOpen;
    private readonly ContextMenu menu = new();

    /// <summary>创建浮窗；可注入只读流量传输用于离线验证，不改用户设置。</summary>
    public MainWindow(AppSettings options, string key, bool persist = true, System.Net.Http.HttpMessageHandler? trafficHandler = null,
        Func<KeeperTrafficSource>? createKeeper = null)
    {
        persistSettings = persist;
        settings = options;
        managementKey = key;
        session = new QuotaSession(settings, key, persistQuotaCache: persist);
        traffic = new TrafficSession(settings, key, trafficHandler, createKeeper);
        InitializeComponent();
        Icon = (System.Windows.Media.ImageSource)FindResource("AppIcon");
        Topmost = settings.AlwaysOnTop;
        WireDetails();
        Gauge.InvokeRequested += () => { pinned = true; Expand(true); };
        WireMenu();
        WireFastMenu();
        Loaded += async (_, _) => await CheckStartupUpdateAsync();
        WireClientFollow();
        WireTimers();
        if (persist) WireTray();
        session.Changed += UpdateViews;
        traffic.Changed += UpdateTraffic;
        SourceInitialized += (_, _) => RestorePosition();
        if (persist) WirePowerRecovery();
        Loaded += async (_, _) => { details.Owner = this; peek.Owner = this; await RefreshAll(); };
        LocationChanged += (_, _) => PositionVisiblePanels();
        DpiChanged += (_, _) => PositionVisiblePanels();
        PreviewKeyDown += OnKeyDown;
        Closing += (_, _) => SavePosition();
        Closed += (_, _) =>
        {
            refreshTimer.Stop(); trafficTimer.Stop(); trafficDisplayTimer.Stop(); clockTimer.Stop(); hoverTimer.Stop();
            tray.ContextMenuStrip?.Dispose(); tray.Dispose(); trayIcon?.Dispose();
            session.Dispose(); traffic.Dispose(); details.Close(); peek.Close();
        };
    }

    private void WireDetails()
    {
        details.RefreshRequested += async () => await RefreshAll(true);
        details.ResetRequested += OnResetRequested;
        details.ClearCooldownRequested += OnClearCooldownRequested;
        details.EditPriorityRequested += OnEditPriorityRequested;
        details.MetricToggleRequested += (account, metric) =>
        {
            var key = QuotaExclusionKey(account);
            var excluded = account.ExcludedMetrics.ToList();
            if (!excluded.Remove(metric)) excluded.Add(metric);
            if (excluded.Count == 0) settings.QuotaExclusions.Remove(key);
            else settings.QuotaExclusions[key] = excluded.ToArray();
            SavePosition();
            UpdateViews();
        };
        details.PrioritySortRequested += enabled =>
        {
            settings.SortAccountsByCpaPriority = enabled;
            SavePosition();
            UpdateViews();
        };
        details.OrderRequested += async (id, destination) =>
        {
            if (PrioritySortActive)
            {
                await MoveCpaPriorityAsync(id, destination);
                return;
            }
            settings.AccountOrder = AccountOrdering.Move(session.Accounts, settings.AccountOrder, id, destination).ToList();
            details.ShowOrderDestination(destination, session.Accounts.Count);
            SavePosition();
            UpdateViews();
        };
        details.SettingsRequested += OpenSettings;
        details.CollapseRequested += Collapse;
        details.PinRequested += value => pinned = value;
        details.TopmostRequested += SetTopmost;
        details.MouseEnter += (_, _) => hoverTimer.Stop();
        details.MouseLeave += (_, _) => hoverTimer.Start();
        peek.MouseEnter += (_, _) => hoverTimer.Stop();
        peek.MouseLeave += (_, _) => hoverTimer.Start();
        peek.DpiChanged += (_, _) => Dispatcher.BeginInvoke(new Action(PositionVisiblePanels));
        details.DpiChanged += (_, _) => Dispatcher.BeginInvoke(new Action(PositionVisiblePanels));
        peek.SizeChanged += (_, _) => { if (peek.IsVisible) PositionPeek(); };
        details.SizeChanged += (_, _) => { if (details.IsVisible) PositionDetails(); };
    }

    private void WireTimers()
    {
        hoverTimer.Tick += (_, _) =>
        {
            if (pinned || dragging || settingsOpen || menu.IsOpen || Gauge.IsMouseOver || details.IsMouseOver || peek.IsMouseOver) return;
            hoverTimer.Stop();
            details.Hide();
            peek.Hide();
            Gauge.ClearHighlight();
        };
        refreshTimer.Interval = TimeSpan.FromSeconds(settings.RefreshSeconds);
        refreshTimer.Tick += async (_, _) => await Task.WhenAll(LoadFastStatusAsync(),
            session.AutoRefreshPaused ? Task.CompletedTask : session.RefreshAsync(scheduled: true));
        trafficTimer.Interval = traffic.PollInterval;
        trafficTimer.Tick += async (_, _) => await traffic.RefreshAsync();
        trafficDisplayTimer.Tick += (_, _) => { UpdateTraffic(); details.UpdateCacheIndicators(DateTimeOffset.Now); };
        clockTimer.Tick += (_, _) => UpdateViews();
        refreshTimer.Start();
        trafficTimer.Start();
        trafficDisplayTimer.Start();
        clockTimer.Start();
    }

    private void WireMenu()
    {
        menu.Style = (Style)FindResource("IconContextMenu");
        var top = MenuAction.Create("始终置顶", "M 5,2 H 13 L 11,7 L 14,11 H 4 L 7,7 Z M 9,11 V 16", true);
        top.IsChecked = settings.AlwaysOnTop;
        top.Click += (_, _) => SetTopmost(top.IsChecked);
        var dock = MenuAction.Create("边缘自动停靠", "M 15,2 V 16 M 3,4 H 11 V 14 H 3 Z M 5.5,9 H 8.5", true);
        dock.IsChecked = settings.DockToEdge;
        dock.Click += (_, _) => { settings.DockToEdge = dock.IsChecked; SavePosition(); };
        var detail = MenuAction.Create("查看全部账号", "M 3,4 H 4 M 7,4 H 15 M 3,9 H 4 M 7,9 H 15 M 3,14 H 4 M 7,14 H 15");
        detail.Click += (_, _) => { pinned = true; Expand(true); };
        var refresh = MenuAction.Create("刷新额度（F5）", "M 15,7 A 6,6 0 1 0 15,11 M 15,2 V 7 H 10");
        refresh.Click += async (_, _) => await RefreshAll(true);
        var configure = MenuAction.Create("设置（Ctrl+,）", "M 3,4 H 15 M 3,9 H 15 M 3,14 H 15 M 6,2 V 6 M 12,7 V 11 M 7,12 V 16");
        configure.Click += (_, _) => OpenSettings();
        var aboutItem = MenuAction.Create("关于与更新", "M 9,2 A 7,7 0 1 1 9,16 A 7,7 0 1 1 9,2 M 9,8 V 12 M 9,5.5 V 5.7");
        aboutItem.Click += (_, _) => OpenAbout();
        var quit = MenuAction.Create("退出浮窗", "M 9,2 H 3 V 16 H 9 M 8,9 H 16 M 13,6 L 16,9 L 13,12");
        quit.Style = (Style)FindResource("IconMenuExit");
        quit.Click += (_, _) => Close();
        foreach (var item in new[] { detail, top, dock, refresh, configure, aboutItem, quit }) menu.Items.Add(item);
        menu.Opened += (_, _) => { top.IsChecked = settings.AlwaysOnTop; dock.IsChecked = settings.DockToEdge; UpdateMenuPriority(); };
        menu.Closed += (_, _) => { hoverTimer.Start(); QueueForegroundUpdate(); };
        Gauge.ContextMenu = menu;
    }

    private void WireTray()
    {
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/App.ico"))!.Stream;
        using var loadedIcon = new System.Drawing.Icon(stream);
        trayIcon = (System.Drawing.Icon)loadedIcon.Clone();
        tray.Icon = trayIcon;
        tray.Text = "Codex 额度浮窗";
        tray.Visible = true;
        tray.DoubleClick += (_, _) => Dispatcher.Invoke(() => ShowFromTray(true));
        var trayMenu = new System.Windows.Forms.ContextMenuStrip();
        trayMenu.Opened += (_, _) => { trayMenuOpen = true; UpdateMenuPriority(); };
        trayMenu.Closed += (_, _) => { trayMenuOpen = false; QueueForegroundUpdate(); };
        trayMenu.Items.Add("显示浮窗", null, (_, _) => Dispatcher.Invoke(() => ShowFromTray()));
        trayMenu.Items.Add("设置", null, (_, _) => Dispatcher.Invoke(OpenSettings));
        trayMenu.Items.Add("关于与更新", null, (_, _) => Dispatcher.Invoke(OpenAbout));
        trayMenu.Items.Add("退出", null, (_, _) => Dispatcher.Invoke(Close));
        tray.ContextMenuStrip = trayMenu;
    }

    private string QuotaExclusionKey(AccountQuota account) => (settings.UseDemo ? "demo" :
        settings.UseLocalAuth ? "local" : settings.ManagementUrl.TrimEnd('/')) + "\n" + account.Id;

    private void UpdateViews()
    {
        var now = DateTimeOffset.Now;
        DisplayAccounts = AccountOrdering.Apply(session.Accounts.Select(a => QuotaRetention.Trim(a, now) with
        {
            ExcludedMetrics = settings.QuotaExclusions.GetValueOrDefault(QuotaExclusionKey(a)) ?? []
        }).ToArray(), settings.AccountOrder);
        var label = session.Loading ? "读取中" : session.Error is not null ? "连接失败" : settings.UseDemo ? "演示" : settings.UseLocalAuth ? "本地" : "CPA";
        Gauge.DisplayMode = settings.QuotaDisplay;
        Gauge.Update(DisplayAccounts, label, now, session.Error is not null, !settings.ReducedMotion);
        details.Update(DisplayAccounts, settings.UseDemo, settings.AlwaysOnTop, pinned,
            session.Error, session.Loading || session.WritingPriority, session.UpdatedAt, settings.UseLocalAuth && !settings.UseDemo, settings.QuotaDisplay,
            windowTopmost: menuHasPriority ? false : null, cacheInterval: TimeSpan.FromSeconds(settings.RefreshSeconds),
            sortByPriority: PrioritySortActive, writingPriority: session.WritingPriority);
        details.Topmost = EffectiveTopmost;
        tray.Text = $"Codex 额度浮窗 · {label}";
        if (peek.IsVisible) UpdatePeek();
        PositionVisiblePanels();
        UpdateTraffic();
    }

    private Task RefreshAll(bool manual = false)
    {
        // 启动、手动刷新和恢复连接立即取数，下一轮自动查询从这里重新计时。
        trafficTimer.Stop();
        trafficTimer.Interval = traffic.PollInterval;
        trafficTimer.Start();
        if (manual) session.PrepareManualRefresh();
        return Task.WhenAll(manual || !session.AutoRefreshPaused ? session.RefreshAsync() : Task.CompletedTask,
            traffic.RefreshAsync(manual), LoadFastStatusAsync());
    }

    private void UpdateTraffic()
    {
        var snapshot = traffic.SnapshotForDisplay(DateTimeOffset.Now);
        Gauge.SetTraffic(snapshot);
        details.SetTraffic(snapshot, settings.UseDemo);
        if (peek.IsVisible && trafficPeek) peek.UpdateTraffic(snapshot, settings.UseDemo);
    }

    private void RestorePosition()
    {
        var point = ScreenPlacement.Restore(this, settings.Left, settings.Top);
        Left = point.X;
        Top = point.Y;
    }

    private bool positioningDetails;

    private void PositionDetails()
    {
        if (DesktopTransitionPending || positioningDetails) return;
        positioningDetails = true;
        try
        {
            var area = ScreenPlacement.WorkArea(this);
            details.FitToWorkArea(area);
            details.UpdateLayout();
            NativePlacement.PlacePopup(this, details);
        }
        finally { positioningDetails = false; }
    }

    private void Expand(bool focus = false)
    {
        if (DesktopTransitionPending || dragging || settingsOpen || hiddenByClient) return;
        hoverTimer.Stop();
        peek.Hide();
        UpdateViews();
        PositionDetails();
        if (!details.IsVisible) details.Reveal(settings.ReducedMotion);
        PositionDetails();
        if (focus) { details.Activate(); details.Focus(); }
    }

    private void Collapse()
    {
        pinned = false;
        hoverTimer.Stop();
        details.Hide();
        peek.Hide();
        Gauge.ClearHighlight();
        Gauge.Focus();
    }

    private void SetTopmost(bool value)
    {
        settings.AlwaysOnTop = value;
        Topmost = EffectiveTopmost;
        details.Topmost = EffectiveTopmost;
        peek.KeepOnTop();
        SavePosition();
        UpdateViews();
    }

    private void OpenSettings()
    {
        if (settingsOpen) return;
        settingsOpen = true;
        hoverTimer.Stop();
        details.Hide();
        peek.Hide();
        var dialog = new SettingsWindow(settings, managementKey)
            { Owner = this, Topmost = Topmost, MaxHeight = ScreenPlacement.WorkArea(this).Height };
        try
        {
            if (dialog.ShowDialog() != true) return;
            var connectionChanged = settings.UseDemo != dialog.Result.UseDemo ||
                settings.UseLocalAuth != dialog.Result.UseLocalAuth ||
                settings.ManagementUrl.TrimEnd('/') != dialog.Result.ManagementUrl.TrimEnd('/') ||
                managementKey != dialog.ManagementKey;
            settings = dialog.Result;
            managementKey = dialog.ManagementKey;
            if (connectionChanged) ResetFastStatus();
            else ShowFastStatus();
            Topmost = EffectiveTopmost;
            refreshTimer.Interval = TimeSpan.FromSeconds(settings.RefreshSeconds);
            session.Configure(settings, managementKey);
            traffic.Configure(settings, managementKey);
            UpdateViews();
            _ = RefreshAll();
        }
        finally { settingsOpen = false; ConfigureClientFollow(); if (pinned && !hiddenByClient) Expand(); }
    }

    private void SavePosition()
    {
        if (!persistSettings) return;
        if (attachedClient == IntPtr.Zero) { settings.Left = Left; settings.Top = Top; }
        try { SettingsStore.Save(settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { MessageBox.Show(this, "无法保存浮窗位置，请检查本地设置目录权限。", "Codex 额度浮窗", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    private void GaugeEntered(object sender, MouseEventArgs e) => ShowPeekAt(e.GetPosition(Gauge).Y);
    private void GaugeLeft(object sender, MouseEventArgs e) => hoverTimer.Start();
    private void GaugePressed(object sender, MouseButtonEventArgs e) => pressStart = e.GetPosition(this);

    private void GaugeMoved(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) { ShowPeekAt(e.GetPosition(Gauge).Y); return; }
        if (pressStart is not { } start || dragging) return;
        var movement = e.GetPosition(this) - start;
        if (movement.Length < 5) return;
        dragging = true;
        pressStart = null;
        details.Hide();
        peek.Hide();
        try { DragMove(); }
        finally
        {
            dragging = false;
            CompleteDrag();
            if (pinned) Expand();
            else if (Gauge.IsMouseOver) ShowPeekAt(Mouse.GetPosition(Gauge).Y);
        }
    }

    private void GaugeReleased(object sender, MouseButtonEventArgs e)
    {
        if (pressStart is null) return;
        pressStart = null;
        ToggleAll();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter || e.Key == Key.Space) { pinned = true; Expand(true); e.Handled = true; }
        if ((e.Key is Key.Up or Key.Down) && !details.IsVisible)
        { ScrollAccounts(e.Key == Key.Down ? 1 : -1); e.Handled = true; }
        if (e.Key == Key.Escape) { Collapse(); e.Handled = true; }
        if (e.Key == Key.F5) { _ = RefreshAll(true); e.Handled = true; }
        if (e.Key == Key.OemComma && Keyboard.Modifiers == ModifierKeys.Control)
        { OpenSettings(); e.Handled = true; }
    }
}
