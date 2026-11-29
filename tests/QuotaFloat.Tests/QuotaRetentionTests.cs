using System.Net;
using System.Text;
using System.Text.Json;
using QuotaFloat.Core;

internal static class QuotaRetentionTests
{
    internal static async Task<int> RunAsync()
    {
        var passed = 0;
        void Check(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException(name);
            Console.WriteLine("通过：" + name);
            passed++;
        }
        var now = new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero);
        var initial = new AccountQuota("demo", "演示", "Codex", 72, 49, now.AddHours(1), now.AddDays(1))
        { AdditionalWindows = [new(30 * 86400, 31, now.AddDays(2))] };
        using var http = new HttpClient(new FakeHandler(request => request.Method == HttpMethod.Get
            ? Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("""{"files":[{"provider":"codex","auth_index":"demo"}]}""", Encoding.UTF8, "application/json") })
            : Task.FromException<HttpResponseMessage>(new TaskCanceledException("模拟发送超时"))));
        var quotaSource = new CpaQuotaSource(http, "http://localhost:8317/v8/management", "fixture");
        var timeout = (await quotaSource.ReadAsync(default)).Single();
        Check(timeout.TimedOut && timeout.Error is not null, "CPA 单账号请求超时可与其他失败区分");
        var original = QuotaSample.Capture(initial, now);
        var serialized = JsonSerializer.Serialize(original);
        var sample = JsonSerializer.Deserialize<QuotaSample>(serialized)!;
        Check(!serialized.Contains("演示") && !serialized.Contains("Codex"), "缓存只保存成功采样的额度与时间");
        var early = QuotaRetention.UseCached(timeout, sample, now.AddHours(14));
        Check(early.CachedAt == now && early.Error is null && early.CacheNotice is not null &&
            early.FiveHourReset == initial.FiveHourReset &&
            QuotaMath.WindowWaterLevel([early], now.AddHours(14), QuotaDisplayMode.FiveHour) == 72,
            "跨重置仍可沿用额度，保留原始重置时间");
        Check(QuotaRetention.Trim(early, now.AddHours(15)).FiveHourRemaining is null &&
            QuotaMath.WindowWaterLevel([early], now.AddHours(15), QuotaDisplayMode.FiveHour) is null &&
            QuotaRetention.Trim(early, now.AddHours(15)).WeeklyRemaining == 49,
            "5h 满三个周期弃用且不影响周额度");
        var weekly = QuotaRetention.UseCached(timeout, sample, now.AddDays(21));
        Check(weekly.WeeklyRemaining is null && WaterColumns.MonthlyRemaining(weekly, now.AddDays(21)) == 31,
            "周额度满21天弃用，月额度继续沿用");
        Check(QuotaRetention.Trim(weekly, now.AddDays(90)) is { CachedAt: null, Error: not null } &&
            WaterColumns.MonthlyRemaining(weekly, now.AddDays(90)) is null, "月额度满90天弃用且不计入水位");
        Check(ResetCycleProgress.Calculate([early], now.AddHours(14)) is null &&
            WaterColumns.Build([early], now.AddHours(14), QuotaDisplayMode.FiveHour)[0].NextReset is null,
            "缓存额度不会被用于推断新的重置时间进度");
        Check(QuotaRetention.UseCached(timeout, null, now) == timeout &&
            QuotaRetention.UseCached(timeout with { Error = "CPA HTTP 500", TimedOut = false }, sample, now).CachedAt is null,
            "无缓存或非超时错误不使用历史额度");
        return passed;
    }
}
