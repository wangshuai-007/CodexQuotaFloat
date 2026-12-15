using System.Net;
using System.Net.Http;
using QuotaFloat.Core;

namespace QuotaFloat;

/// <summary>刷新互斥与版本隔离；切换源后旧请求无法污染新界面。</summary>
public sealed class QuotaSession : IDisposable
{
    private readonly HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(12), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
    private readonly HttpClient localHttp = new(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 2 * 1024 * 1024 };
    private CancellationTokenSource requestCancellation = new();
    private int version;
    private AppSettings settings;
    private string key;
    private IQuotaSource? source;
    private readonly bool persistQuotaCache;
    private string? cacheSource;
    private Dictionary<string, QuotaSample> quotaCache = new(StringComparer.Ordinal);
    public IReadOnlyList<AccountQuota> Accounts { get; private set; } = [];
    public string? Error { get; private set; }
    public bool Loading { get; private set; }
    internal bool RedeemingReset { get; private set; }
    internal bool ClearingCooldown { get; private set; }
    internal bool WritingPriority { get; private set; }
    public bool AutoRefreshPaused { get; private set; }
    public DateTimeOffset? UpdatedAt { get; private set; }
    public event Action? Changed;

    public QuotaSession(AppSettings options, string managementKey, bool persistQuotaCache = false)
    { settings = options; key = managementKey; this.persistQuotaCache = persistQuotaCache; }

    /// <summary>清空旧来源数据并取消旧请求，不把CPA失败回退为假数据。</summary>
    public void Configure(AppSettings options, string managementKey)
    {
        ResetRequests();
        settings = options;
        key = managementKey;
        Accounts = [];
        UpdatedAt = null;
        Error = null;
        Loading = false;
        AutoRefreshPaused = false;
        Changed?.Invoke();
    }

    private void ResetRequests()
    {
        version++;
        requestCancellation.Cancel();
        (source as IDisposable)?.Dispose();
        source = null;
        requestCancellation.Dispose();
        requestCancellation = new CancellationTokenSource();
        http.CancelPendingRequests();
        localHttp.CancelPendingRequests();
        Loading = false;
    }

    /// <summary>唤醒后重建额度来源；保留上次快照和账号顺序，旧请求不能覆盖新结果。</summary>
    internal void ResetAfterResume() => ResetRequests();

    /// <summary>读取所选数据源；错误保留旧快照并明确标注，鉴权失败暂停定时刷新。</summary>
    public async Task RefreshAsync(bool scheduled = false)
    {
        if (Loading || RedeemingReset || ClearingCooldown || WritingPriority) return;
        var current = version;
        var token = requestCancellation.Token;
        Loading = true;
        Error = null;
        Changed?.Invoke();
        try
        {
            var active = source ??= settings.UseDemo ? new DemoQuotaSource(settings.DemoCount) :
                settings.UseLocalAuth ? LocalSource() :
                new CpaQuotaSource(http, settings.ManagementUrl, key);
            var items = await active.ReadAsync(token);
            if (current != version) return;
            var now = DateTimeOffset.Now;
            Accounts = active is CpaQuotaSource ? ApplyCpaCache(items, now, scheduled) : items;
            UpdatedAt = now;
            AutoRefreshPaused = false;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { return; }
        catch (Exception error) when (error is HttpRequestException or System.Text.Json.JsonException or
            FormatException or ArgumentException or OperationCanceledException or TimeoutException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or ObjectDisposedException)
        {
            if (current != version) return;
            Error = settings.UseLocalAuth && !settings.UseDemo ? LocalCodexQuotaSource.SafeError(error) : CpaQuotaSource.SafeError(error);
            if (source is CpaQuotaSource && Accounts.Count > 0 &&
                (error is OperationCanceledException or TimeoutException ||
                 error is HttpRequestException { StatusCode: { } status } && CpaQuotaSource.IsTransientGatewayError((int)status)))
            {
                var now = DateTimeOffset.Now;
                var failure = error is HttpRequestException { StatusCode: { } code } ? $"CPA HTTP {(int)code}" : "请求超时";
                Accounts = Accounts.Select(account => AccountWithFailedRefresh(account, failure, now, scheduled)).ToArray();
            }
            AutoRefreshPaused = error is ArgumentException || settings.UseLocalAuth && error is FormatException ||
                error is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden };
        }
        finally
        {
            if (current == version) { Loading = false; Changed?.Invoke(); }
        }
    }

    internal async Task<string?> RedeemResetAsync(string accountId, string creditId)
    {
        if (Loading || RedeemingReset || ClearingCooldown || WritingPriority) return "CPA 操作正在进行，请稍后再试。";
        if (Error is not null || source is not CpaQuotaSource cpa ||
            !Accounts.Any(account => account.Id == accountId && account.CachedAt is null &&
                account.ResetCredits.Any(card => card.Id == creditId && card.IsAvailable(DateTimeOffset.Now))))
            return "该账号的重置卡已不可用，请刷新后再试。";
        var current = version;
        RedeemingReset = true;
        string? result;
        try { result = await cpa.RedeemResetAsync(accountId, creditId, requestCancellation.Token); }
        catch (OperationCanceledException) { result = "重置请求已中断，结果未知；请刷新核对。"; }
        finally { RedeemingReset = false; }
        if (current == version) await RefreshAsync();
        return result;
    }

    internal async Task<string?> ClearCooldownAsync(string accountId)
    {
        if (Loading || RedeemingReset || ClearingCooldown || WritingPriority) return "CPA 操作正在进行，请稍后再试。";
        if (Error is not null || source is not CpaQuotaSource cpa ||
            !Accounts.Any(account => account.Id == accountId && account.CpaFrozenModels.Any(model => model.IsActive(DateTimeOffset.Now))))
            return "账号已无可解除的模型冻结，请刷新核对。";
        var current = version;
        ClearingCooldown = true;
        string? result;
        try { result = await cpa.ClearCooldownAsync(accountId, requestCancellation.Token); }
        catch (OperationCanceledException) { return "解除冻结请求已中断，请刷新核对。"; }
        finally { ClearingCooldown = false; }
        if (current != version) return "数据来源已切换，请在原 CPA 核对结果。";
        await RefreshAsync();
        if (result is not null) return result;
        if (Error is not null) return "CPA 已接受解除冻结，但刷新失败，请手动核对。";
        return Accounts.FirstOrDefault(account => account.Id == accountId) is not { } refreshed
            ? "CPA 已接受解除冻结，但刷新后未找到该账号。"
            : refreshed.CpaFrozenModels.Count != 0 ? "CPA 仍报告模型冻结，可能已再次进入冷却。"
            : refreshed.CpaUnavailable ? "模型冻结已解除，但 CPA 仍标记账号不可用。" : null;
    }

    internal async Task<string?> WritePrioritiesAsync(IReadOnlyList<CpaPriorityChange> changes)
    {
        if (Loading || RedeemingReset || ClearingCooldown || WritingPriority) return "CPA 操作正在进行，请稍后再试。";
        if (Error is not null || source is not CpaQuotaSource cpa) return "请先刷新 CPA 账号列表。";
        var current = version;
        WritingPriority = true;
        Changed?.Invoke();
        string? result;
        try { result = await cpa.WritePrioritiesAsync(changes, requestCancellation.Token); }
        catch (OperationCanceledException) { result = "优先级写入中断，结果未知，请刷新核对。"; }
        finally
        {
            WritingPriority = false;
            if (current == version) await RefreshAsync();
        }
        return current == version ? result ?? (Error is null ? null : "CPA 已确认写入，但列表刷新失败。")
            : "数据来源已切换，请在原 CPA 核对写入结果。";
    }

    private AccountQuota AccountWithFailedRefresh(AccountQuota account, string failure, DateTimeOffset now, bool scheduled)
    {
        if (!quotaCache.TryGetValue(account.Id, out var sample)) return account;
        var failed = new AccountQuota(account.Id, account.Name, account.Plan, null, null, null, null, failure)
            { TransientFailure = failure };
        var retained = QuotaRetention.UseCached(failed, sample, now);
        return retained with { RetryProgress = QuotaRetryProgress.Record(account.RetryProgress,
            retained.CachedAt is not null, scheduled, now) };
    }

    private IReadOnlyList<AccountQuota> ApplyCpaCache(IReadOnlyList<AccountQuota> items, DateTimeOffset now, bool scheduled)
    {
        var endpoint = CpaQuotaSource.ValidateUrl(settings.ManagementUrl).AbsoluteUri;
        if (cacheSource != endpoint)
        {
            cacheSource = endpoint;
            quotaCache = persistQuotaCache ? QuotaCacheStore.Load(endpoint) : new(StringComparer.Ordinal);
        }
        var next = new Dictionary<string, QuotaSample>(StringComparer.Ordinal);
        var previous = Accounts.Where(account => account.RetryProgress is not null)
            .ToDictionary(account => account.Id, account => account.RetryProgress, StringComparer.Ordinal);
        var accounts = items.Select(account =>
        {
            if (account.Error is null && account.Id.Length > 0)
            {
                next[account.Id] = QuotaSample.Capture(account, now);
                return account;
            }
            if (account.TransientFailure is null || !quotaCache.TryGetValue(account.Id, out var sample)) return account;
            var retained = QuotaRetention.UseCached(account, sample, now);
            if (retained.CachedAt is not null) next[account.Id] = sample;
            return retained with { RetryProgress = QuotaRetryProgress.Record(previous.GetValueOrDefault(account.Id),
                retained.CachedAt is not null, scheduled, now) };
        }).ToArray();
        if (persistQuotaCache && (next.Count != quotaCache.Count || next.Any(entry =>
            !quotaCache.TryGetValue(entry.Key, out var old) || !ReferenceEquals(old, entry.Value))))
            QuotaCacheStore.Save(endpoint, next);
        quotaCache = next;
        return accounts;
    }

    /// <summary>结束请求与HTTP资源生命周期。</summary>
    public void Dispose()
    {
        version++;
        requestCancellation.Cancel();
        requestCancellation.Dispose();
        http.Dispose();
        localHttp.Dispose();
        (source as IDisposable)?.Dispose();
    }

    private IQuotaSource LocalSource()
    {
        var cli = string.IsNullOrWhiteSpace(settings.LocalAuthPath) ? LocalCodexCli.Find() : null;
        return cli is null ? new LocalCodexQuotaSource(localHttp, settings.LocalAuthPath) : new CodexCliQuotaSource(cli);
    }

    /// <summary>手动刷新重新连接本地CLI，及时读取其它程序更新的登录状态。</summary>
    public void PrepareManualRefresh()
    {
        if (Loading || !settings.UseLocalAuth || settings.UseDemo) return;
        (source as IDisposable)?.Dispose();
        source = null;
    }
}
