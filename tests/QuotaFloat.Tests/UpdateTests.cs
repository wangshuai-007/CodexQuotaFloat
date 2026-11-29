using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QuotaFloat.Core;

internal static class UpdateTests
{
    internal static async Task<int> RunAsync()
    {
        var passed = 0;
        void Check(string name, bool valid)
        {
            if (!valid) throw new InvalidOperationException(name);
            Console.WriteLine("通过：" + name); passed++;
        }
        var content = Encoding.UTF8.GetBytes("installer fixture");
        var hash = Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();
        string Metadata(string tag = "v1.2.0", bool prerelease = false, bool draft = false, string? url = null, string? digest = null) =>
            JsonSerializer.Serialize(new { tag_name = tag, prerelease, draft, assets = new[] {
                new { name = "CodexQuotaFloat-1.2.0-win-x64-setup.exe",
                    browser_download_url = url ?? GitHubUpdates.Repository + "/releases/download/v1.2.0/CodexQuotaFloat-1.2.0-win-x64-setup.exe",
                    digest = digest ?? "sha256:" + hash } } });
        UpdateRelease? Parse(string json, string current = "1.1.0")
        {
            using var data = JsonDocument.Parse(json);
            return GitHubUpdates.Parse(data.RootElement, Version.Parse(current));
        }
        var release = Parse(Metadata())!;
        Check("识别正式新版安装包", release.Version == new Version(1, 2, 0));
        Check("相同版本不升级", Parse(Metadata(), "1.2.0") is null);
        Check("不降级", Parse(Metadata(), "2.0.0") is null);
        Check("忽略预览版", Parse(Metadata(prerelease: true)) is null);
        Check("忽略草稿", Parse(Metadata(draft: true)) is null);
        foreach (var invalid in new[] { Metadata(url: "https://evil.example/setup.exe"), Metadata(digest: "bad"),
            Metadata(tag: "v1.2.0-beta"), Metadata(tag: "v9.0.0") })
        {
            try { Parse(invalid); Check("拒绝不兼容发布信息", false); }
            catch (FormatException) { Check("拒绝不兼容发布信息", true); }
        }
        using var client = new GitHubUpdates(new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) }));
        var transfer = new TransferReport();
        var path = await client.DownloadAsync(release, null, default, transfer);
        Check("合法安装包SHA256通过", File.ReadAllBytes(path).SequenceEqual(content));
        Check("下载结束时报告完整字节数、总大小和速率", transfer.Last is { } sample && sample.Received == content.Length &&
            sample.Length == content.Length && sample.BytesPerSecond > 0);
        File.Delete(path);
        try { await client.DownloadAsync(release with { Digest = new string('0', 64) }, null, default); Check("拒绝哈希不匹配", false); }
        catch (FormatException) { Check("拒绝哈希不匹配", true); }
        using var redirect = new GitHubUpdates(new Handler(_ => {
            var response = new HttpResponseMessage(HttpStatusCode.Redirect);
            response.Headers.Location = new Uri("https://evil.example/payload");
            return response;
        }));
        try { await redirect.DownloadAsync(release, null, default); Check("阻断非GitHub重定向", false); }
        catch (FormatException) { Check("阻断非GitHub重定向", true); }
        using var cancelled = new CancellationTokenSource(); cancelled.Cancel();
        try { await client.DownloadAsync(release, null, cancelled.Token); Check("支持取消下载", false); }
        catch (OperationCanceledException) { Check("支持取消下载", true); }
        var big = new byte[8 * 1024 * 1024 + 3];
        new Random(42).NextBytes(big);
        var parallelAsset = release with { Digest = Convert.ToHexString(SHA256.HashData(big)) };
        using var parallel = new GitHubUpdates(new RangeHandler(big));
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var combined = new TransferReport();
        path = await parallel.DownloadAsync(parallelAsset, null, deadline.Token, combined);
        Check("四段并发且乱序写入后安装包完整，进度汇总四路字节",
            File.ReadAllBytes(path).SequenceEqual(big) && combined.Last is { Connections: 4 } p && p.Received == big.Length);
        File.Delete(path);
        using var fallback = new GitHubUpdates(new RangeHandler(big, ignoreParts: true));
        combined = new();
        path = await fallback.DownloadAsync(parallelAsset, null, deadline.Token, combined);
        Check("分段被代理忽略时回退单连接且仍校验完整文件",
            File.ReadAllBytes(path).SequenceEqual(big) && combined.Last is { Connections: 1 });
        File.Delete(path);
        using var invalidRange = new GitHubUpdates(new RangeHandler(big, invalidRange: true));
        try { await invalidRange.DownloadAsync(parallelAsset, null, deadline.Token); Check("拒绝无效 Content-Range", false); }
        catch (FormatException error) when (error.Message.Contains("分段范围")) { Check("拒绝无效 Content-Range", true); }
        passed += await CheckErrorsAsync();
        return passed;
    }

    private static async Task<int> CheckErrorsAsync()
    {
        var cases = new[] { (HttpStatusCode.Forbidden, true, "次数已用尽"),
            (HttpStatusCode.Forbidden, false, "访问权限"), (HttpStatusCode.NotFound, false, "正式Release"),
            ((HttpStatusCode)429, false, "次数已用尽") };
        foreach (var (code, limited, expected) in cases)
        {
            using var client = new GitHubUpdates(new Handler(_ =>
            {
                var response = new HttpResponseMessage(code);
                if (limited) response.Headers.Add("X-RateLimit-Remaining", "0");
                response.Headers.Add("X-RateLimit-Reset", "1794448800");
                return response;
            }));
            try { await client.CheckAsync(new Version(1, 1, 0), default); throw new InvalidOperationException("错误被吞掉"); }
            catch (UpdateCheckFailure error)
            {
                if (!UpdateCheckFailure.Describe(error).Contains(expected))
                    throw new InvalidOperationException("更新错误原因不明确");
                Console.WriteLine("通过：更新错误明确区分 " + (int)code + " / " + expected);
            }
        }
        if (!UpdateCheckFailure.Describe(new HttpRequestException()).Contains("网络") ||
            !UpdateCheckFailure.Describe(new OperationCanceledException()).Contains("超时"))
            throw new InvalidOperationException("网络或超时错误未区分");
        return cases.Length + 1;
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> action) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        { token.ThrowIfCancellationRequested(); return Task.FromResult(action(request)); }
    }
    private sealed class TransferReport : IProgress<UpdateTransfer>
    {
        internal UpdateTransfer? Last;
        public void Report(UpdateTransfer value) => Last = value;
    }

    private sealed class RangeHandler(byte[] content, bool ignoreParts = false, bool invalidRange = false) : HttpMessageHandler
    {
        private readonly TaskCompletionSource allParts = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int requested;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var range = request.Headers.Range?.Ranges.Single();
            if (range is null) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(content) };
            var from = (int)range.From!.Value;
            var to = (int)range.To!.Value;
            if (to != 0)
            {
                if (ignoreParts) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(content) };
                if (Interlocked.Increment(ref requested) == 4) allParts.SetResult();
                await allParts.Task.WaitAsync(token);
                if (!invalidRange) await Task.Delay(15 * (4 - from / (content.Length / 4)), token);
            }
            var body = new ByteArrayContent(content, from, to - from + 1);
            body.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(
                invalidRange && to != 0 ? from + 1 : from, to, content.Length);
            return new(HttpStatusCode.PartialContent) { Content = body };
        }
    }
}
