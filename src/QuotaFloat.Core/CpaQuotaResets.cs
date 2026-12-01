using System.Collections.Concurrent;
using System.Text.Json;

namespace QuotaFloat.Core;

/// <summary>服务端重置卡。缺少 ID 表示仅有次数摘要，不能兑换。</summary>
public sealed record QuotaResetCredit(string? Id, DateTimeOffset? ExpiresAt)
{
    public bool IsAvailable(DateTimeOffset now) => ExpiresAt is null || ExpiresAt > now;
}

public sealed partial class CpaQuotaSource
{
    private const string ResetUrl = "https://chatgpt.com/backend-api/wham/rate-limit-reset-credits";
    private readonly ConcurrentDictionary<string, ResetSnapshot> resetSnapshots = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string Account, string Credit), string> redeemIds = new();
    private sealed record ResetSnapshot(int? Count, DateTimeOffset ReadAt, Dictionary<string, string> Headers,
        IReadOnlyList<QuotaResetCredit>? Credits);

    private async Task<IReadOnlyList<QuotaResetCredit>> ReadResetCreditsAsync(Uri root, bool modern, string id,
        Dictionary<string, string> headers, JsonElement usage, CancellationToken token)
    {
        if (!usage.TryGetProperty("rate_limit_reset_credits", out var summary) || summary.ValueKind != JsonValueKind.Object ||
            !summary.TryGetProperty("available_count", out var available) || available.ValueKind != JsonValueKind.Number ||
            !available.TryGetInt32(out var count) || count <= 0)
        {
            resetSnapshots.TryRemove(id, out _);
            return [];
        }
        count = Math.Min(count, 1000);
        var credits = await GetResetDetailsAsync(root, modern, id, headers, count, token);
        // 明细校验失败时不猜测卡 ID，也不允许使用摘要中的次数。
        return credits ?? Enumerable.Repeat(new QuotaResetCredit(null, null), count).ToArray();
    }

    private async Task<IReadOnlyList<QuotaResetCredit>?> GetResetDetailsAsync(Uri root, bool modern,
        string id, Dictionary<string, string> headers, int? count, CancellationToken token)
    {
        var now = DateTimeOffset.UtcNow;
        if (!resetSnapshots.TryGetValue(id, out var snapshot) || now - snapshot.ReadAt >= TimeSpan.FromMinutes(1) ||
            snapshot.Credits is not null && count is not null && (snapshot.Count ?? snapshot.Credits.Count) != count ||
            snapshot.Headers.GetValueOrDefault("ChatGPT-Account-Id") != headers.GetValueOrDefault("ChatGPT-Account-Id"))
        {
            IReadOnlyList<QuotaResetCredit>? credits = null;
            try
            {
                using var detail = await ResetRequestAsync(root, modern, id, headers, null, token);
                credits = ReadAvailable(detail.RootElement, DateTimeOffset.UtcNow);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { } // 无可验证的卡明细。
            catch (Exception error) when (error is HttpRequestException or JsonException or FormatException) { }
            snapshot = new(count, DateTimeOffset.UtcNow, headers, credits);
            resetSnapshots[id] = snapshot;
        }
        return snapshot.Credits;
    }

    private static IReadOnlyList<QuotaResetCredit> ReadAvailable(JsonElement body, DateTimeOffset now)
    {
        if (!body.TryGetProperty("credits", out var list) || list.ValueKind != JsonValueKind.Array)
            throw new FormatException("重置卡明细格式不兼容。");
        var result = new List<QuotaResetCredit>();
        foreach (var item in list.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object) continue;
            var id = CpaParser.Text(item, "id");
            if (string.IsNullOrWhiteSpace(id) || CpaParser.Text(item, "status") != "available" ||
                CpaParser.Text(item, "reset_type") != "codex_rate_limits") continue;
            DateTimeOffset? expires = null;
            if (item.TryGetProperty("expires_at", out var expiration) && expiration.ValueKind != JsonValueKind.Null)
            {
                if (expiration.ValueKind != JsonValueKind.String || !expiration.TryGetDateTimeOffset(out var date)) continue;
                expires = date;
            }
            if (expires is null || expires > now) result.Add(new(id, expires));
        }
        return result.OrderBy(card => card.ExpiresAt ?? DateTimeOffset.MaxValue)
            .ThenBy(card => card.Id, StringComparer.Ordinal).DistinctBy(card => card.Id).ToArray();
    }

    /// <summary>使用同一账号、同一卡的幂等请求编号；无已读的可用明细时不发送兑换。</summary>
    public async Task<string?> RedeemResetAsync(string accountId, string creditId, CancellationToken token)
    {
        if (!resetSnapshots.TryGetValue(accountId, out var snapshot) ||
            snapshot.Credits?.Any(credit => credit.Id == creditId && credit.IsAvailable(DateTimeOffset.UtcNow)) != true)
            return "重置卡已不可用，请刷新后再试。";
        var root = ValidateUrl(managementUrl);
        var payload = JsonSerializer.Serialize(new { credit_id = creditId,
            redeem_request_id = redeemIds.GetOrAdd((accountId, creditId), _ => Guid.NewGuid().ToString("D")) });
        try
        {
            using var result = await ResetRequestAsync(root, root.AbsolutePath.Contains("/v8/", StringComparison.OrdinalIgnoreCase),
                accountId, snapshot.Headers, payload, token);
            return CpaParser.Text(result.RootElement, "code") switch
            {
                "reset" => null,
                "nothing_to_reset" => "当前额度无需重置；未消耗重置卡。",
                "no_credit" or "already_redeemed" => "这张重置卡已不可用，已重新查询。",
                _ => "服务未确认重置成功；请刷新查看额度和重置卡状态。"
            };
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { return "重置请求超时，结果未知；请先刷新核对。"; }
        catch (HttpRequestException error)
        { return error.StatusCode is { } status ? $"重置请求返回 HTTP {(int)status}；请刷新核对。" : "无法确认重置结果，请刷新核对。"; }
        catch (Exception error) when (error is JsonException or FormatException)
        { return "重置响应无法识别；请刷新核对。"; }
        finally { resetSnapshots.TryRemove(accountId, out _); }
    }

    private async Task<JsonDocument> ResetRequestAsync(Uri root, bool modern, string id, Dictionary<string, string> headers,
        string? payload, CancellationToken token)
    {
        var request = new Dictionary<string, object> {
            ["auth_index"] = id, ["method"] = payload is null ? "GET" : "POST",
            ["url"] = payload is null ? ResetUrl : ResetUrl + "/consume", ["header"] = headers };
        if (payload is not null)
        {
            request["header"] = new Dictionary<string, string>(headers) { ["Content-Type"] = "application/json" };
            request["data"] = payload;
        }
        using var response = await RequestAsync(root, modern ? "requests/api-call" : "api-call", request, token);
        using var wrapper = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        var result = wrapper.RootElement;
        if (result.ValueKind != JsonValueKind.Object || !result.TryGetProperty("status_code", out var code) ||
            code.ValueKind != JsonValueKind.Number || !code.TryGetInt32(out var status))
            throw new FormatException("重置卡代理响应格式不兼容。");
        if (status is < 200 or >= 300) throw new HttpRequestException("重置卡请求未成功。", null, (System.Net.HttpStatusCode)status);
        if (!result.TryGetProperty("body", out var body)) throw new FormatException("缺少重置卡响应。");
        using var decoded = body.ValueKind == JsonValueKind.String ? JsonDocument.Parse(body.GetString() ?? "{}") : null;
        var value = decoded?.RootElement ?? body;
        if (value.ValueKind != JsonValueKind.Object) throw new FormatException("重置卡响应格式不兼容。");
        return JsonDocument.Parse(value.GetRawText());
    }
}
