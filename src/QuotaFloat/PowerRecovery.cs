using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace QuotaFloat;

public partial class MainWindow
{
    private const int PowerBroadcast = 0x0218;
    private const int ResumeAutomatic = 0x0012;
    private const int DisplayChange = 0x007E;
    private const int SessionChange = 0x02B1;
    private HwndSource? powerSource;
    private DispatcherTimer? resumeTimer;
    private bool sessionNotifications;
    private bool refreshAfterTransition;
    private bool DesktopTransitionPending => resumeTimer?.IsEnabled == true;

    private void WirePowerRecovery()
    {
        SourceInitialized += (_, _) =>
        {
            powerSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            powerSource?.AddHook(PowerMessage);
            if (powerSource is { } source)
                sessionNotifications = WTSRegisterSessionNotification(source.Handle, 0); // 只监听本会话。
        };
        Closing += (_, _) =>
        {
            if (sessionNotifications && powerSource is { IsDisposed: false } source)
                WTSUnRegisterSessionNotification(source.Handle);
            sessionNotifications = false;
        };
        Closed += (_, _) =>
        {
            resumeTimer?.Stop();
            if (powerSource is { IsDisposed: false }) powerSource.RemoveHook(PowerMessage);
        };
    }

    private IntPtr PowerMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        var refresh = message == PowerBroadcast && wParam.ToInt64() == ResumeAutomatic ||
            message == SessionChange && wParam.ToInt64() is 1 or 3 or 8 or 15;
        if (refresh || message == DisplayChange) QueueDesktopRecovery(refresh);
        return IntPtr.Zero;
    }

    private void QueueDesktopRecovery(bool refresh)
    {
        if (!DesktopTransitionPending) clientProbeGeneration++;
        refreshAfterTransition |= refresh;
        resumeTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background,
            ResumeTick, Dispatcher);
        resumeTimer.Stop();
        resumeTimer.Start();
    }

    private async void ResumeTick(object? sender, EventArgs e)
    {
        resumeTimer?.Stop();
        var refresh = refreshAfterTransition;
        refreshAfterTransition = false;
        peek.Hide();
        try
        {
            if (!settings.FollowCodex && !dragging && !settingsOpen) RestorePosition();
            UpdateMenuPriority();
            FollowClient();
            PositionVisiblePanels();
        }
        catch (Win32Exception)
        {
            tray.Text = "Codex 额度浮窗 · 显示环境切换中，稍后重新定位";
            QueueDesktopRecovery(refresh);
            return;
        }
        if (!refresh) return;
        session.ResetAfterResume();
        traffic.Configure(settings, managementKey);
        await RefreshAll();
    }

    private async Task CheckDesktopRecoveryAsync(List<string> report)
    {
        var handled = false;
        var previous = session.Accounts;
        refreshTimer.Stop(); // 避免定时刷新被误认为重连后的恢复。
        PowerMessage(IntPtr.Zero, SessionChange, new IntPtr(4), IntPtr.Zero, ref handled);
        if (DesktopTransitionPending) throw new InvalidOperationException("RDP 断开不应触发恢复");
        PowerMessage(IntPtr.Zero, PowerBroadcast, new IntPtr(ResumeAutomatic), IntPtr.Zero, ref handled);
        PowerMessage(IntPtr.Zero, SessionChange, new IntPtr(3), IntPtr.Zero, ref handled);
        PowerMessage(IntPtr.Zero, DisplayChange, IntPtr.Zero, IntPtr.Zero, ref handled);
        if (!DesktopTransitionPending || !refreshAfterTransition || !ReferenceEquals(previous, session.Accounts))
            throw new InvalidOperationException("唤醒、RDP 重连、显示变化应合并，等待时保留快照");
        for (var i = 0; i < 40 && (DesktopTransitionPending || ReferenceEquals(previous, session.Accounts)); i++)
            await Task.Delay(100);
        if (DesktopTransitionPending || ReferenceEquals(previous, session.Accounts) || session.Error is not null)
            throw new InvalidOperationException("桌面切换后未完成恢复和刷新");
        refreshTimer.Start();
        report.Add("通过：模拟唤醒、RDP 重连及显示变化合并恢复，保留旧快照直到新数据到达");
    }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSRegisterSessionNotification(IntPtr window, uint flags);

    [DllImport("wtsapi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSUnRegisterSessionNotification(IntPtr window);
}
