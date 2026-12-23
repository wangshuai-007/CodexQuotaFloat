using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using QuotaFloat.Core;

namespace QuotaFloat;

public partial class MainWindow
{
    private readonly HttpClient fastHttp = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
    private readonly MenuItem fastMenu = MenuAction.Create("CPA Fast", FastGlyph.Bolt, checkable: true, filled: true);
    private CpaFastStatus? fastStatus;
    private CancellationTokenSource? fastRequest;
    private bool fastWriting;
    private string? fastError;
    private DateTimeOffset fastRetryAt;

    private bool FastDue => settings.FastAutoOffAt <= DateTimeOffset.UtcNow;
    private bool CanToggleFast => !fastWriting && (fastStatus switch
    {
        { Managed: true } => true,
        { CanRecover: true } => true,
        { Global: true } or { Conflict: true } => false,
        not null => true,
        _ => settings.FastAutoOffAt.HasValue
    });

    private bool HasFastConnection => !settings.UseDemo && !settings.UseLocalAuth &&
        !string.IsNullOrWhiteSpace(managementKey) && Uri.TryCreate(settings.ManagementUrl, UriKind.Absolute, out var uri) &&
        uri.AbsolutePath.TrimEnd('/').EndsWith("/v8/management", StringComparison.OrdinalIgnoreCase);

    private void WireFastMenu()
    {
        fastMenu.Click += async (_, _) => await LoadFastStatusAsync(toggle: true);
        trafficDisplayTimer.Tick += async (_, _) =>
        {
            if (FastDue && DateTimeOffset.UtcNow >= fastRetryAt && fastRequest is null && HasFastConnection)
                await LoadFastStatusAsync();
        };
        menu.Items.Insert(1, fastMenu);
        menu.Opened += async (_, _) => { if (fastStatus is null) await LoadFastStatusAsync(); };
        Closed += (_, _) => { fastRequest?.Cancel(); fastHttp.Dispose(); };
        ShowFastStatus();
    }

    private void ResetFastStatus()
    {
        fastRequest?.Cancel();
        fastRequest = null;
        fastWriting = false;
        fastStatus = null;
        fastError = null;
        fastRetryAt = default;
        ShowFastStatus();
    }

    private async Task LoadFastStatusAsync(bool toggle = false, CpaFastMode? source = null)
    {
        if (!HasFastConnection || (toggle ? !CanToggleFast : fastRequest is not null)) return;
        var autoOff = FastDue;
        var deadline = settings.FastAutoOffAt;
        var recover = toggle && fastStatus?.CanRecover == true;
        var enabling = toggle && !autoOff && fastStatus is { Managed: false } && !recover;
        // 手动操作优先于后台读取；写入仍保持串行。
        if (toggle) fastRequest?.Cancel();
        using var request = new CancellationTokenSource();
        fastRequest = request;
        fastWriting = toggle || autoOff;
        ShowFastStatus();
        try
        {
            source ??= new CpaFastMode(fastHttp, settings.ManagementUrl, managementKey);
            if (recover && MessageBox.Show(this,
                "CPA 返回了一条无归属标记的全局 Codex Fast 规则。如果这是你之前从浮窗开启的，可以关闭这条规则；其他规则不会改动。",
                "关闭未标记的 Fast", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK)
                return;
            var status = recover ? await source.CloseUnmarkedAsync(request.Token) :
                toggle || autoOff ? await source.SetAsync(enabling, request.Token) : await source.ReadAsync(request.Token);
            if (fastRequest != request) return;
            fastStatus = status;
            fastError = null;
            fastRetryAt = default;
            if (autoOff && !toggle && settings.FastAutoOffAt == deadline) ClearFastDeadline();
            if (toggle && enabling && !status.Managed && (status.Conflict || status.Global))
                MessageBox.Show(this, "服务器已有 Fast 规则或档位冲突，未改动现有规则。", "CPA Fast");
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (FastTimerSaveException error)
        {
            if (autoOff) fastRetryAt = DateTimeOffset.UtcNow.AddMinutes(1);
            fastError = error.Message;
            if (toggle) MessageBox.Show(this, error.Message + "，请检查本地设置目录权限。", "CPA Fast");
        }
        catch (Exception error) when (error is HttpRequestException or ArgumentException or JsonException or
            FormatException or InvalidOperationException or OperationCanceledException or IOException)
        {
            if (fastRequest != request) return;
            if (autoOff) fastRetryAt = DateTimeOffset.UtcNow.AddMinutes(1);
            fastStatus = null;
            fastError = error is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden }
                ? "管理密钥无权访问" : "服务器状态未确认";
            if (toggle) MessageBox.Show(this, "未能确认 CPA Fast 状态。请按 F5 重新读取后再操作。", "CPA Fast");
        }
        finally
        {
            if (fastRequest == request)
            {
                fastRequest = null;
                fastWriting = false;
                if (!request.IsCancellationRequested) ShowFastStatus();
            }
        }
    }

    private sealed class FastTimerSaveException(Exception cause) : IOException("无法保存 Fast 计时设置", cause);

    private void ClearFastDeadline()
    {
        if (settings.FastAutoOffAt is null) return;
        var previous = settings.FastAutoOffAt;
        settings.FastAutoOffAt = null;
        try { if (persistSettings) SettingsStore.Save(settings); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            settings.FastAutoOffAt = previous;
            throw new FastTimerSaveException(error);
        }
    }

    private void ShowFastStatus()
    {
        fastMenu.Visibility = HasFastConnection ? Visibility.Visible : Visibility.Collapsed;
        var status = fastStatus;
        fastMenu.IsChecked = status?.Global == true;
        Gauge.SetFastIndicator(status?.Global == true ? "FAST" : status?.Partial == true ? "F·部分" : "");
        fastMenu.IsEnabled = HasFastConnection && CanToggleFast;
        var label = fastWriting ? "CPA Fast · 正在同步…" : status switch
        {
            { Managed: true, Conflict: true } => "关闭 CPA Fast · 存在规则冲突",
            { Managed: true } => "关闭 CPA 全局 Fast",
            { CanRecover: true } => "关闭未标记的 CPA Fast（需确认）",
            { Global: true } => "CPA 全局 Fast · 服务器规则，请在 CPA 关闭",
            { Conflict: true } => "CPA Fast · 存在服务器规则冲突",
            _ when FastDue => "立即关闭浮窗 Fast",
            { Partial: true } => "开启 CPA 全局 Fast（服务器部分已启用）",
            not null when !FastDue => "开启 CPA 全局 Fast",
            _ when settings.FastAutoOffAt.HasValue => "立即关闭浮窗 Fast",
            _ => "CPA Fast · " + (fastError ?? "尚未读取")
        };
        if (!fastWriting && fastError is not null && (status is not null || settings.FastAutoOffAt.HasValue))
            label += " · " + fastError;
        if (fastRequest is null && status is not { Global: true, Managed: false } && settings.FastAutoOffAt is { } deadline)
            label += FastDue ? " · 已到期，等待重试" : $" · {deadline.LocalDateTime:MM-dd HH:mm} 自动关闭";
        MenuAction.SetLabel(fastMenu, label);
    }
}
