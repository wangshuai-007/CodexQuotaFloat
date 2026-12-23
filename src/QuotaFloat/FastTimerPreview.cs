using System.Net;
using System.Net.Http;
using System.Text.Json;
using QuotaFloat.Core;

namespace QuotaFloat;

public partial class MainWindow
{
    internal static async Task CheckFastTimerAsync(List<string> report)
    {
        var handler = new FastTimerHandler();
        using var http = new HttpClient(handler);
        var deadline = new DateTimeOffset(DateTime.Today.AddDays(1).AddHours(22).AddMinutes(30));
        var options = new AppSettings { UseDemo = false, FastAutoOffAt = deadline };
        var source = new CpaFastMode(http, options.ManagementUrl, "fixture");
        static MainWindow Fixture(AppSettings settings)
        {
            var window = new MainWindow(settings, "fixture", false);
            window.trafficTimer.Stop();
            window.refreshTimer.Stop();
            window.trafficDisplayTimer.Stop();
            return window;
        }
        var first = Fixture(options);
        try
        {
            await first.LoadFastStatusAsync(source: source);
            await first.LoadFastStatusAsync(true, source);
            await first.LoadFastStatusAsync(source: source);
            if (options.FastAutoOffAt != deadline || handler.Writes != 1)
                throw new InvalidOperationException("开启或刷新改变了 Fast 预约时刻");
            handler.PauseNextRead = true;
            var pendingRead = first.LoadFastStatusAsync(source: source);
            if (pendingRead.IsCompleted || !first.fastMenu.IsEnabled)
                throw new InvalidOperationException("后台读取不应禁用 Fast 手动关闭");
            await first.LoadFastStatusAsync(true, source);
            await pendingRead;
            if (options.FastAutoOffAt != deadline || handler.Writes != 2 || first.fastMenu.IsChecked)
                throw new InvalidOperationException("手动关闭 Fast 没有关闭规则并保留预约");
            await first.LoadFastStatusAsync(true, source);
            if (options.FastAutoOffAt != deadline || !first.fastMenu.IsChecked)
                throw new InvalidOperationException("重新开启 Fast 应沿用原预约");
            report.Add("通过：手动关闭和重新开启 Fast 均保留原预约时刻");
        }
        finally { first.Close(); }

        var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(options))!;
        if (restored.FastAutoOffAt != options.FastAutoOffAt || restored.FastAutoOffAt == null)
            throw new InvalidOperationException("Fast 截止时间未持久化");
        restored.FastAutoOffAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        var restarted = Fixture(restored);
        try
        {
            handler.Offline = true;
            await restarted.LoadFastStatusAsync(source: source);
            if (!restarted.FastDue || restarted.fastRetryAt <= DateTimeOffset.UtcNow)
                throw new InvalidOperationException("离线时未保留逾期任务");
            if (!restarted.fastMenu.IsEnabled) throw new InvalidOperationException("逾期关闭失败后应允许手动重试");
            handler.Offline = false;
            await restarted.LoadFastStatusAsync(source: source);
            await restarted.LoadFastStatusAsync(source: source);
            if (restored.FastAutoOffAt != null || restarted.fastStatus?.Managed != false || handler.Writes != 4)
                throw new InvalidOperationException("逾期 Fast 未在恢复连接后关闭或重复写入");
            report.Add("通过：Fast 重启后识别逾期，断网保留任务，恢复连接只补关一次");
        }
        finally { restarted.Close(); }

        handler.Rules = """[{"models":[{"name":"gpt-*","protocol":"codex"}],"params":{"service_tier":"priority"}}]""";
        restored.FastAutoOffAt = deadline;
        var external = Fixture(restored);
        try
        {
            await external.LoadFastStatusAsync(source: source);
            if (!external.fastMenu.IsEnabled || !external.fastMenu.IsChecked ||
                external.fastMenu.ToolTip is not System.Windows.Controls.TextBlock tip ||
                !tip.Text.Contains("需确认") || tip.Text.Contains("自动关闭"))
                throw new InvalidOperationException("无标记 Fast 应允许确认关闭，但不能显示自动关闭承诺");
            restored.FastAutoOffAt = DateTimeOffset.UtcNow.AddMinutes(-1);
            await external.LoadFastStatusAsync(source: source);
            if (handler.Writes != 4 || external.fastStatus is not { Global: true, Managed: false })
                throw new InvalidOperationException("预约到期不得修改外部 Fast 规则");
            report.Add("通过：无标记 Fast 可点击确认关闭，但预约到期不写入 CPA");
        }
        finally { external.Close(); }
    }

    private sealed class FastTimerHandler : HttpMessageHandler
    {
        public int Writes;
        public bool Offline;
        public bool PauseNextRead;
        public string Rules = "[]";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (Offline) throw new HttpRequestException();
            if (request.Method == HttpMethod.Get && PauseNextRead)
            {
                PauseNextRead = false;
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            }
            if (request.Method == HttpMethod.Put)
            {
                Rules = await request.Content!.ReadAsStringAsync(token);
                Writes++;
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent("{\"override\":" + Rules + "}", System.Text.Encoding.UTF8, "application/json") };
        }
    }
}
