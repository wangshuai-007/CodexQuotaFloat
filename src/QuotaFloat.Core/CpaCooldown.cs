using System.Net;
using System.Text.Json;

namespace QuotaFloat.Core;

public sealed record CpaModelCooldown(string Model, DateTimeOffset? RetryAt)
{
    public bool IsActive(DateTimeOffset now) => RetryAt is null || RetryAt > now;
}

public sealed partial class CpaQuotaSource
{
    private static IReadOnlyList<CpaModelCooldown> ReadFrozenModels(JsonElement account, DateTimeOffset now)
    {
        if (!account.TryGetProperty("cooldowns", out var entries) || entries.ValueKind != JsonValueKind.Array) return [];
        return entries.EnumerateArray()
            .Where(entry => CpaParser.Text(entry, "scope") == "model")
            .Select(entry => new CpaModelCooldown(CpaParser.Text(entry, "model_key")?.Trim() ?? "", ReadDeadline(entry, "retry_at")))
            .Where(entry => entry.Model.Length > 0 && entry.IsActive(now))
            .OrderBy(entry => entry.RetryAt ?? DateTimeOffset.MaxValue)
            .ThenBy(entry => entry.Model, StringComparer.Ordinal)
            .DistinctBy(entry => entry.Model, StringComparer.Ordinal).ToArray();
    }

    private static DateTimeOffset? ReadDeadline(JsonElement node, string field) =>
        node.TryGetProperty(field, out var deadline) && deadline.ValueKind == JsonValueKind.String &&
        deadline.TryGetDateTimeOffset(out var date) && date > DateTimeOffset.MinValue ? date : null;

    /// <summary>清除所选账号的 CPA 调度冷却，不调用上游配额或账号启停接口。</summary>
    public async Task<string?> ClearCooldownAsync(string accountId, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(accountId)) return "缺少账号索引，无法解除冻结。";
        var root = ValidateUrl(managementUrl);
        var path = root.AbsolutePath.Contains("/v8/", StringComparison.OrdinalIgnoreCase) ? "routing/cooldown/reset" : "reset-quota";
        try
        {
            using var response = await RequestAsync(root, path, new { auth_index = accountId }, token);
            using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
            return CpaParser.Text(body.RootElement, "status") == "ok" &&
                CpaParser.Text(body.RootElement, "auth_index") == accountId ? null : "CPA 未确认解除冻结，请刷新核对。";
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { return "解除冻结请求超时，结果未知，请刷新核对。"; }
        catch (HttpRequestException error)
        {
            return error.StatusCode switch
            {
                HttpStatusCode.NotFound => "CPA 未找到该账号或不支持解除冻结，请核对版本后刷新。",
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "CPA 拒绝解除冻结，请检查管理权限。",
                { } status => $"解除冻结返回 HTTP {(int)status}，请刷新核对。",
                _ => "无法连接 CPA，未能确认冻结状态。"
            };
        }
        catch (JsonException) { return "CPA 返回格式不兼容，未能确认冻结状态。"; }
    }
}
