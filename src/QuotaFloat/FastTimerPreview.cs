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
            await first.LoadFastStatusAsync(true, source);
            if (options.FastAutoOffAt != null || handler.Writes != 2)
                throw new InvalidOperationException("手动关闭 Fast 未清除计时");
            await first.LoadFastStatusAsync(true, source);
            if (options.FastAutoOffAt != null) throw new InvalidOperationException("重新开启不应恢复上一次预约");
            options.FastAutoOffAt = deadline;
            report.Add("通过：Fast 开启和刷新保留预约时刻，手动关闭清除一次性预约");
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
            handler.Offline = false;
            await restarted.LoadFastStatusAsync(source: source);
            await restarted.LoadFastStatusAsync(source: source);
            if (restored.FastAutoOffAt != null || restarted.fastStatus?.Managed != false || handler.Writes != 4)
                throw new InvalidOperationException("逾期 Fast 未在恢复连接后关闭或重复写入");
            report.Add("通过：Fast 重启后识别逾期，断网保留任务，恢复连接只补关一次");
        }
        finally { restarted.Close(); }
    }

    private sealed class FastTimerHandler : HttpMessageHandler
    {
        public int Writes;
        public bool Offline;
        private string rules = "[]";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (Offline) throw new HttpRequestException();
            if (request.Method == HttpMethod.Put)
            {
                rules = await request.Content!.ReadAsStringAsync(token);
                Writes++;
            }
            return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent("{\"override\":" + rules + "}", System.Text.Encoding.UTF8, "application/json") };
        }
    }
}
