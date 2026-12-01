using System.Net;
using System.Text.Json;
using QuotaFloat.Core;

internal static class CpaResetTests
{
    internal static async Task<int> RunAsync()
    {
        var passed = 0;
        void Check(bool condition, string description)
        {
            if (!condition) throw new InvalidOperationException(description);
            Console.WriteLine("通过：" + description);
            passed++;
        }
        var now = DateTimeOffset.UtcNow;
        var details = 0;
        var redeems = 0;
        var throttle = false;
        object Credit(string id, int days, string status = "available") => new
        {
            id, status, expires_at = now.AddDays(days), reset_type = "codex_rate_limits"
        };
        static HttpResponseMessage Response(object body, int status = 200) => new(HttpStatusCode.OK)
        { Content = new StringContent(JsonSerializer.Serialize(new { status_code = status, body = JsonSerializer.Serialize(body) })) };
        using var client = new HttpClient(new FakeHandler(async request =>
        {
            if (request.Method == HttpMethod.Get)
                return new HttpResponseMessage(HttpStatusCode.OK)
                { Content = new StringContent("""{"files":[{"provider":"codex","auth_index":"a","account_id":"workspace"}]}""") };
            using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
            var root = json.RootElement;
            var url = root.GetProperty("url").GetString()!;
            if (url.EndsWith("/usage", StringComparison.Ordinal))
                return Response(new { plan_type = "plus", rate_limit_reset_credits = new { available_count = 4 } });
            Check(request.RequestUri!.AbsolutePath == "/v8/management/requests/api-call" &&
                root.GetProperty("auth_index").GetString() == "a" &&
                root.GetProperty("header").GetProperty("ChatGPT-Account-Id").GetString() == "workspace",
                "重置请求通过 CPA 绑定所选账号");
            if (!url.EndsWith("/consume", StringComparison.Ordinal))
            {
                details++;
                return throttle ? Response(new { }, 429) : Response(new { credits = new[] {
                    Credit("four", 4), Credit("old", -1), Credit("one", 1), Credit("two", 2),
                    Credit("three", 3), Credit("used", 5, "redeemed") } });
            }
            redeems++;
            using var payload = JsonDocument.Parse(root.GetProperty("data").GetString()!);
            Check(root.GetProperty("method").GetString() == "POST" && payload.RootElement.GetProperty("credit_id").GetString() == "one" &&
                Guid.TryParse(payload.RootElement.GetProperty("redeem_request_id").GetString(), out _), "只兑换选定的卡并携带幂等编号");
            return Response(new { code = "reset" });
        }));
        var cpa = new CpaQuotaSource(client, "http://localhost:8317/v8/management", "fixture");
        var account = (await cpa.ReadAsync(default)).Single();
        Check(account.ResetCredits.Select(card => card.Id).SequenceEqual(new[] { "one", "two", "three", "four" }),
            "仅显示可用未到期的重置卡，并按到期排序");
        await cpa.ReadAsync(default);
        Check(details == 1 && redeems == 0, "轮询复用重置卡明细且不触发兑换");
        Check(await cpa.RedeemResetAsync("a", "old", default) is not null && redeems == 0, "禁止兑换过期卡");
        Check(await cpa.RedeemResetAsync("a", "one", default) is null && redeems == 1, "确认重置结果");
        Check(await cpa.RedeemResetAsync("a", "one", default) is not null && redeems == 1, "兑换后刷新前不可重复提交");
        throttle = true;
        account = (await cpa.ReadAsync(default)).Single();
        Check(account.ResetCredits.Count == 4 && account.ResetCredits.All(card => card.Id is null), "明细被限流时只展示不可点击的次数");
        await cpa.ReadAsync(default);
        Check(details == 2, "明细限流不会在每轮额度查询时重试");
        return passed;
    }
}
