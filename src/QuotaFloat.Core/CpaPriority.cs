using System.Net;
using System.Text.Json;

namespace QuotaFloat.Core;

public sealed record CpaPriorityChange(string Id, string Target, int Previous, int Value);

public static class CpaPriority
{
    public static IReadOnlyList<AccountQuota> Sort(IReadOnlyList<AccountQuota> rows) =>
        rows.OrderByDescending(row => row.CpaPriority).ToArray();

    /// <summary>优先只改被移动的账号；数值无空位时仅调整必要的相邻账号。</summary>
    public static IReadOnlyList<CpaPriorityChange>? Move(IReadOnlyList<AccountQuota> displayed, string id, int destination)
    {
        var rows = displayed.Where(row => row.CpaPriority is not null).ToList();
        var from = rows.FindIndex(row => row.Id == id);
        if (from < 0 || rows[from].CpaPriorityTarget is null) return null;
        var to = Math.Clamp(destination, 0, rows.Count - 1);
        if (to == from) return [];
        var moved = rows[from];
        rows.RemoveAt(from);
        rows.Insert(to, moved);
        long? above = to > 0 ? rows[to - 1].CpaPriority : null;
        long? below = to + 1 < rows.Count ? rows[to + 1].CpaPriority : null;
        var candidates = new[] { below + 1, above - 1, below, above }.OfType<long>().Distinct();

        List<CpaPriorityChange>? Fit(long value)
        {
            var result = new List<CpaPriorityChange>();
            bool Add(AccountQuota row, long next)
            {
                if (next == row.CpaPriority) return true;
                if (row.CpaPriorityTarget is not { } target || next < int.MinValue || next > int.MaxValue) return false;
                result.Add(new(row.Id, target, row.CpaPriority!.Value, (int)next));
                return true;
            }
            if (!Add(moved, value)) return null;
            var limit = value + 1;
            for (var i = to - 1; i >= 0 && rows[i].CpaPriority < limit; i--, limit++)
                if (!Add(rows[i], limit)) return null;
            limit = value - 1;
            for (var i = to + 1; i < rows.Count && rows[i].CpaPriority > limit; i++, limit--)
                if (!Add(rows[i], limit)) return null;
            return result;
        }

        return candidates.Select(Fit).OfType<List<CpaPriorityChange>>().OrderBy(result => result.Count).FirstOrDefault();
    }
}

public sealed partial class CpaQuotaSource
{
    private static int? ReadPriority(JsonElement entry) =>
        !entry.TryGetProperty("priority", out var value) ? 0 :
        value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    private static string? PriorityTarget(JsonElement entry)
    {
        var file = CpaParser.Text(entry, "name");
        return !Flag(entry, "runtime_only") && !string.IsNullOrWhiteSpace(CpaParser.Text(entry, "auth_index")) &&
            file?.EndsWith(".json", StringComparison.OrdinalIgnoreCase) == true &&
            !file.Contains('/') && !file.Contains('\\') ? CpaParser.Text(entry, "id") ?? file : null;
    }

    /// <summary>校验修改前的优先级，仅更新 priority 字段，重新读取 CPA 结果。</summary>
    public async Task<string?> WritePrioritiesAsync(IReadOnlyList<CpaPriorityChange> changes, CancellationToken token)
    {
        if (changes.Count == 0) return null;
        var root = ValidateUrl(managementUrl);
        var modern = root.AbsolutePath.Contains("/v8/", StringComparison.OrdinalIgnoreCase);
        var done = 0;
        string Failure(string reason) => $"已收到 {done}/{changes.Count} 项写入确认。{reason} 请以刷新后的 CPA 数据为准。";
        bool Matches(JsonElement[] entries, CpaPriorityChange change, int expected)
        {
            var targets = entries.Where(entry => CpaParser.Text(entry, "name") == change.Target ||
                CpaParser.Text(entry, "id") == change.Target).ToArray();
            return targets.Length == 1 && PriorityTarget(targets[0]) == change.Target && IsCodex(targets[0]) && !Flag(targets[0], "disabled") &&
                CpaParser.Text(targets[0], "auth_index") == change.Id && ReadPriority(targets[0]) == expected;
        }
        try
        {
            var before = await ReadInventoryAsync(root, modern, token);
            if (changes.Any(change => !Matches(before, change, change.Previous)))
                return "账号或优先级已在 CPA 中变更，未写入。请刷新后再试。";
            foreach (var change in changes)
            {
                using var response = await RequestAsync(root, modern ? "credentials/fields" : "auth-files/fields",
                    new { name = change.Target, priority = change.Value }, token, HttpMethod.Patch);
                using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
                if (CpaParser.Text(body.RootElement, "status") != "ok") return Failure("CPA 未确认本次写入。");
                done++;
            }
            var after = await ReadInventoryAsync(root, modern, token);
            return changes.All(change => Matches(after, change, change.Value)) ? null : Failure("读回值与请求不一致。");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return Failure("操作超时。"); }
        catch (HttpRequestException error)
        {
            return Failure(error.StatusCode switch
            {
                HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed => "当前 CPA 不支持此编辑接口，或账号已移除。",
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "CPA 拒绝修改，请检查管理权限。",
                { } status => $"CPA 返回 HTTP {(int)status}。",
                _ => "无法连接 CPA。"
            });
        }
        catch (Exception error) when (error is JsonException or FormatException)
        { return Failure("CPA 响应格式不兼容。"); }
    }
}
