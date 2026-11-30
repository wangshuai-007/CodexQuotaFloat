namespace QuotaFloat.Core;

/// <summary>CPA 单账号暂时查询失败时，只在最后一次成功取样后的三个对应周期内使用其额度。</summary>
public static class QuotaRetention
{
    internal const int FiveHour = 5 * 3600;
    internal const int Week = 7 * 86400;

    public static bool WithinLimit(DateTimeOffset captured, DateTimeOffset now, double seconds) =>
        double.IsFinite(seconds) && seconds > 0 && now >= captured && (now - captured).TotalSeconds < 3d * seconds;

    public static AccountQuota UseCached(AccountQuota failed, QuotaSample? sample, DateTimeOffset now)
    {
        if (failed.TransientFailure is null || sample is null) return failed;
        return Trim(failed with
        {
            FiveHourRemaining = sample.FiveHourRemaining, WeeklyRemaining = sample.WeeklyRemaining,
            FiveHourReset = sample.FiveHourReset, WeeklyReset = sample.WeeklyReset,
            AdditionalWindows = sample.AdditionalWindows, CachedAt = sample.CapturedAt, Error = null
        }, now);
    }

    public static AccountQuota Trim(AccountQuota account, DateTimeOffset now)
    {
        if (account.CachedAt is not { } captured) return account;
        var five = WithinLimit(captured, now, FiveHour) && account.FiveHourRemaining is not null;
        var week = WithinLimit(captured, now, Week) && account.WeeklyRemaining is not null;
        var others = account.AdditionalWindows.Where(window => window.Remaining is not null &&
            WithinLimit(captured, now, window.Seconds)).ToArray();
        var any = five || week || others.Length > 0;
        return account with
        {
            FiveHourRemaining = five ? account.FiveHourRemaining : null, WeeklyRemaining = week ? account.WeeklyRemaining : null,
            FiveHourReset = five ? account.FiveHourReset : null, WeeklyReset = week ? account.WeeklyReset : null,
            AdditionalWindows = others, CachedAt = any ? captured : null,
            RetryProgress = any ? account.RetryProgress : null,
            Error = any ? null : $"{account.TransientFailure} · 旧额度已超出保留期限"
        };
    }

    internal static bool WindowUsable(AccountQuota account, DateTimeOffset? reset, DateTimeOffset now, double seconds) =>
        account.CachedAt is { } captured ? WithinLimit(captured, now, seconds) : !(reset <= now);
}

/// <summary>最近成功的数值和时间，不保存名称、套餐、认证或响应正文。</summary>
public sealed record QuotaSample(DateTimeOffset CapturedAt, double? FiveHourRemaining, double? WeeklyRemaining,
    DateTimeOffset? FiveHourReset, DateTimeOffset? WeeklyReset, IReadOnlyList<AdditionalQuotaWindow> AdditionalWindows)
{
    public static QuotaSample Capture(AccountQuota account, DateTimeOffset now) =>
        new(now, account.FiveHourRemaining, account.WeeklyRemaining, account.FiveHourReset, account.WeeklyReset,
            account.AdditionalWindows);
}
