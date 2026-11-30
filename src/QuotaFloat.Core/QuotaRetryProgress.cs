namespace QuotaFloat.Core;

/// <summary>三格记录连续失败的同步周期；只表示同步状态，不改变缓存额度的有效期。</summary>
public sealed record QuotaRetryProgress(int Block, DateTimeOffset StartedAt)
{
    public static QuotaRetryProgress? Record(QuotaRetryProgress? previous, bool usingCache, bool scheduled, DateTimeOffset now)
        => !usingCache ? null : previous is null ? new(1, now) :
            scheduled && previous.Block < 3 ? new(previous.Block + 1, now) : previous;

    public double Fraction(int slot, DateTimeOffset now, TimeSpan interval)
        => slot < Block ? 1 : slot > Block ? 0 :
            Math.Clamp((now - StartedAt).TotalSeconds / interval.TotalSeconds, 0, 1);
}
