using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Interop;
using System.ComponentModel;

namespace QuotaFloat;

public partial class MainWindow
{
    private readonly DispatcherTimer clientTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private bool hiddenByClient;
    private bool restorePinnedDetails;
    private Func<IntPtr?>? clientHandleReader;
    private Func<IntPtr?> discoverClient = CodexClientWindows.FindClient;
    private bool clientProbePending;
    private int clientProbeGeneration;
    private IntPtr attachedClient;
    private Func<IntPtr, bool>? coverageReader;
    private Func<IntPtr> foregroundReader = ClientAttachment.ForegroundWindow;
    private ForegroundWatcher? foregroundWatcher;
    private bool foregroundUpdateQueued;
    private bool menuHasPriority;
    private bool EffectiveTopmost => !menuHasPriority && attachedClient == IntPtr.Zero && settings.AlwaysOnTop;
    private IEnumerable<IntPtr> OwnHandles => new Window[] { this, details, peek }.Select(w => new WindowInteropHelper(w).Handle);
    private readonly MenuItem followMenu = MenuAction.Create("跟随 Codex 客户端",
        "M 2,2 H 12 V 11 H 2 Z M 2,5 H 12 M 8,13 V 16 H 16 V 8 H 14", true);

    private void WireClientFollow()
    {
        followMenu.Click += (_, _) =>
        {
            if (!ApplyFollowStartup(followMenu.IsChecked))
            { followMenu.IsChecked = settings.FollowCodex; return; }
            settings.FollowCodex = followMenu.IsChecked;
            SavePosition();
            ConfigureClientFollow();
        };
        menu.Items.Insert(3, followMenu);
        menu.Opened += (_, _) => followMenu.IsChecked = settings.FollowCodex;
        clientTimer.Tick += (_, _) => FollowClient();
        Loaded += (_, _) =>
        {
            StartForegroundWatcher();
            if (settings.FollowCodex) ApplyFollowStartup(true, false);
            ConfigureClientFollow();
        };
        Closed += (_, _) => { clientProbeGeneration++; clientTimer.Stop(); StopForegroundWatcher(); };
    }

    private void ConfigureClientFollow()
    {
        clientProbeGeneration++;
        followMenu.IsChecked = settings.FollowCodex;
        if (settings.FollowCodex) clientTimer.Start();
        else clientTimer.Stop();
        FollowClient();
    }

    private void StartForegroundWatcher()
    {
        if (foregroundWatcher is not null) return;
        try { foregroundWatcher = new ForegroundWatcher(QueueForegroundUpdate); }
        catch (Win32Exception)
        { tray.Text = "Codex 额度浮窗 · 无法监听前台窗口及右键菜单"; }
    }

    private void StopForegroundWatcher()
    {
        try { foregroundWatcher?.Dispose(); foregroundWatcher = null; }
        catch (Win32Exception)
        { tray.Text = "Codex 额度浮窗 · 前台监听释放失败"; }
    }

    private void QueueForegroundUpdate()
    {
        if (foregroundUpdateQueued || Dispatcher.HasShutdownStarted) return;
        foregroundUpdateQueued = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(() =>
        {
            foregroundUpdateQueued = false;
            UpdateMenuPriority();
            if (settings.FollowCodex) FollowClient();
        }));
    }

    private void UpdateMenuPriority()
    {
        if (DesktopTransitionPending) return;
        var active = menu.IsOpen || trayMenuOpen || foregroundWatcher?.IsMenuActive() == true;
        if (active == menuHasPriority) return;
        menuHasPriority = active;
        if (active)
        {
            peek.Hide();
            Gauge.ClearHighlight();
        }
        Topmost = EffectiveTopmost;
        details.Topmost = EffectiveTopmost;
    }

    private async void FollowClient()
    {
        if (DesktopTransitionPending || settingsOpen || dragging) return;
        IntPtr? target;
        if (!settings.FollowCodex) target = IntPtr.Zero;
        else if (clientHandleReader is { } fixture) target = fixture();
        else
        {
            // 前台切换和轮询共用一次探测；UI 不等待其他窗口处理消息。
            if (clientProbePending) return;
            var generation = clientProbeGeneration;
            clientProbePending = true;
            try { target = await Task.Run(discoverClient); }
            finally { clientProbePending = false; }
            if (generation != clientProbeGeneration || !settings.FollowCodex ||
                DesktopTransitionPending || settingsOpen || dragging) return;
        }
        ApplyClientTarget(target);
    }

    private void ApplyClientTarget(IntPtr? target)
    {
        var next = target ?? IntPtr.Zero;
        if (next != attachedClient)
        {
            attachedClient = next;
            Topmost = EffectiveTopmost;
            details.Topmost = EffectiveTopmost;
            peek.KeepOnTop();
            if (next == IntPtr.Zero) RestorePosition();
        }
        if (next == IntPtr.Zero)
        {
            ApplyClientVisibility(true);
            if (target is null) tray.Text = "Codex 额度浮窗 · 无法附着，已独立显示";
            else if (settings.FollowCodex) tray.Text = "Codex 额度浮窗 · 未找到客户端，独立显示";
            return;
        }
        var available = CodexClientWindows.IsAvailable(next);
        var foreground = foregroundReader();
        var covered = coverageReader?.Invoke(next) ?? ClientAttachment.CoveredBy(next, foreground, OwnHandles);
        ApplyClientVisibility(available is null ? true : available == true && !covered);
        if (IsVisible && available == true && !menuHasPriority)
        {
            try
            {
                if (!ClientAttachment.Place(this, next, OwnHandles, FollowOffset,
                    interacting: IsActive || details.IsActive, foreground: foreground)) AttachmentFailed();
            }
            catch (Win32Exception) { AttachmentFailed(); }
            peek.KeepOnTop();
        }
    }

    private void AttachmentFailed()
    {
        attachedClient = IntPtr.Zero;
        Topmost = EffectiveTopmost;
        details.Topmost = EffectiveTopmost;
        peek.KeepOnTop();
        RestorePosition();
        ApplyClientVisibility(true);
        tray.Text = "Codex 额度浮窗 · 附着失败，已独立显示";
    }

    private void ApplyClientVisibility(bool? clientVisible)
    {
        if (settingsOpen || dragging) return;
        if (clientVisible is null)
        {
            tray.Text = "Codex 额度浮窗 · 无法读取客户端窗口状态";
            return; // 读取失败不猜测状态，不反复闪烁或强制隐藏。
        }
        if (settings.FollowCodex && clientVisible == false)
        {
            if (hiddenByClient) return;
            restorePinnedDetails = pinned && details.IsVisible;
            hiddenByClient = true;
            hoverTimer.Stop();
            menu.IsOpen = false;
            peek.Hide();
            details.Hide();
            Gauge.ClearHighlight();
            Hide();
            return;
        }
        if (!hiddenByClient) return;
        hiddenByClient = false;
        RestorePosition();
        var activated = ShowActivated;
        ShowActivated = false;
        Show();
        ShowActivated = activated;
        if (restorePinnedDetails && pinned) Expand();
        restorePinnedDetails = false;
    }

    private void ShowFromTray(bool showDetails = false)
    {
        RestorePosition();
        hiddenByClient = false;
        Show();
        Activate();
        SavePosition();
        if (showDetails) { pinned = true; Expand(true); }
    }
}
