using System.Net;
using System.Text.Json;
using QuotaFloat.Core;

internal static class CpaCooldownTests
{
    internal static async Task<int> RunAsync()
    {
        var passed = 0;
        void Check(bool ok, string label)
        {
            if (!ok) throw new InvalidOperationException(label);
            Console.WriteLine("通过：" + label);
            passed++;
        }

        foreach (var version in new[] { "v8", "v0" })
        {
            var active = true;
            var unavailable = false;
            var cleared = 0;
            var now = DateTimeOffset.UtcNow;
            var retry = now.AddHours(2);
            var root = $"/{version}/management/";
            static HttpResponseMessage Reply(object value) => new(HttpStatusCode.OK)
                { Content = new StringContent(JsonSerializer.Serialize(value)) };
            using var client = new HttpClient(new FakeHandler(async request =>
            {
                var path = request.RequestUri!.AbsolutePath;
                if (path == root + (version == "v8" ? "credentials" : "auth-files"))
                    return Reply(new { files = new[] { new { provider = "codex", auth_index = "selected", unavailable,
                        cooldowns = active ? new[] {
                            new { scope = "model", model_key = "gpt-frozen", retry_at = retry },
                            new { scope = "model", model_key = "gpt-expired", retry_at = now.AddHours(-1) },
                            new { scope = "credential", model_key = "", retry_at = retry }
                        } : [] } } });
                using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
                if (path == root + (version == "v8" ? "requests/api-call" : "api-call"))
                    return json.RootElement.GetProperty("url").GetString()!.EndsWith("/usage", StringComparison.Ordinal)
                        ? Reply(new { status_code = 200, body = new { rate_limit = new {
                            primary_window = new { used_percent = 60, limit_window_seconds = 18000 },
                            secondary_window = new { used_percent = 20, limit_window_seconds = 604800 } } } })
                        : Reply(new { status_code = 200, body = new { credits = Array.Empty<object>() } });
                Check(path == root + (version == "v8" ? "routing/cooldown/reset" : "reset-quota") &&
                    request.Method == HttpMethod.Post && request.Headers.Authorization?.Parameter == "fixture" &&
                    json.RootElement.EnumerateObject().Count() == 1 &&
                    CpaParser.Text(json.RootElement, "auth_index") == "selected",
                    $"{version} 只清除指定账号 CPA 冷却，不访问重置卡或账号启停接口");
                if (cleared++ == 0) return Reply(new { status = "ok", auth_index = "other" });
                active = false;
                unavailable = false;
                return Reply(new { status = "ok", auth_index = "selected" });
            }));
            var cpa = new CpaQuotaSource(client, $"http://localhost:8317{root}", "fixture");
            var account = (await cpa.ReadAsync(default)).Single();
            Check(!account.CpaUnavailable && account.FiveHourRemaining == 40 &&
                account.CpaFrozenModels.Single() == new CpaModelCooldown("gpt-frozen", retry),
                $"{version} 模型冻结不抹掉账号正常额度，也不展示过期模型");
            unavailable = true;
            account = (await cpa.ReadAsync(default)).Single();
            Check(account.CpaUnavailable && account.Error?.Contains("模型冻结") == true &&
                account.CpaFrozenModels.Count == 1 && cleared == 0, $"{version} 冻结与账号不可用同时发生时可区分，不自动解冻");
            Check(await cpa.ClearCooldownAsync("selected", default) is not null, $"{version} 回执账号不匹配不报成功");
            Check(await cpa.ClearCooldownAsync("selected", default) is null &&
                (await cpa.ReadAsync(default)).Single().CpaFrozenModels.Count == 0, $"{version} 解冻后以读回的模型状态为准");
        }
        return passed;
    }
}
