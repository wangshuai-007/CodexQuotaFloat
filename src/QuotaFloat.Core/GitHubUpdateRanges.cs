using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;

namespace QuotaFloat.Core;

public sealed partial class GitHubUpdates
{
    private static void RequireRange(HttpResponseMessage response, long from, long to, long total)
    {
        var range = response.Content.Headers.ContentRange;
        if (total <= 0 || total > MaxInstallerBytes || range?.Unit != "bytes" ||
            range.From != from || range.To != to || range.Length != total ||
            (response.Content.Headers.ContentLength is { } length && length != to - from + 1) ||
            response.Content.Headers.ContentEncoding.Count != 0)
            throw new FormatException("GitHub 安装包分段范围不匹配");
    }

    private async Task<bool> TrySaveParallelAsync(Uri asset, string path, long total, string expected,
        IProgress<int>? progress, IProgress<UpdateTransfer>? transfer, CancellationToken token)
    {
        const int connections = 4;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var gate = new object();
        var watch = Stopwatch.StartNew();
        long received = 0, reported = 0;
        var lastReport = TimeSpan.Zero;
        void Report(int count)
        {
            if (progress is null && transfer is null) return;
            lock (gate)
            {
                received += count;
                var now = watch.Elapsed;
                if (now - lastReport < TimeSpan.FromMilliseconds(300) && received != total) return;
                progress?.Report((int)(100 * received / total));
                transfer?.Report(new(received, total, (received - reported) / Math.Max(0.001, (now - lastReport).TotalSeconds))
                    { Connections = connections });
                reported = received;
                lastReport = now;
            }
        }

        var tasks = Array.Empty<Task>();
        try
        {
            using var file = File.OpenHandle(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                FileOptions.Asynchronous | FileOptions.RandomAccess, preallocationSize: total);
            RandomAccess.SetLength(file, total);
            tasks = Enumerable.Range(0, connections).Select(index => DownloadPartAsync(index)).ToArray();
            await Task.WhenAll(tasks).ConfigureAwait(false);

            async Task DownloadPartAsync(int index)
            {
                try
                {
                    var from = total * index / connections;
                    var to = total * (index + 1) / connections - 1;
                    var (part, _) = await DownloadResponseAsync(asset, stop.Token, new(from, to)).ConfigureAwait(false);
                    using (part)
                    {
                        if (part.StatusCode is HttpStatusCode.OK or HttpStatusCode.RequestedRangeNotSatisfiable)
                            throw new RangeUnavailable();
                        part.EnsureSuccessStatusCode();
                        if (part.StatusCode != HttpStatusCode.PartialContent) throw new FormatException("未收到安装包分段");
                        RequireRange(part, from, to, total);
                        await using var input = await part.Content.ReadAsStreamAsync(stop.Token).ConfigureAwait(false);
                        var buffer = new byte[128 * 1024];
                        var offset = from;
                        int count;
                        while ((count = await input.ReadAsync(buffer, stop.Token).ConfigureAwait(false)) != 0)
                        {
                            if (offset + count > to + 1) throw new IOException("安装包分段大小超出声明范围");
                            await RandomAccess.WriteAsync(file, buffer.AsMemory(0, count), offset, stop.Token).ConfigureAwait(false);
                            offset += count;
                            Report(count);
                        }
                        if (offset != to + 1) throw new IOException("安装包分段未接收完整");
                    }
                }
                catch { stop.Cancel(); throw; }
            }
        }
        catch when (!token.IsCancellationRequested &&
            tasks.SelectMany(task => task.Exception?.InnerExceptions.AsEnumerable() ?? []).ToArray() is { Length: > 0 } errors &&
            errors.All(error => error is RangeUnavailable))
        {
            File.Delete(path);
            progress?.Report(0);
            transfer?.Report(new(0, total, 0));
            return false;
        }
        await using var package = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        VerifyDigest(await SHA256.HashDataAsync(package, token).ConfigureAwait(false), expected);
        return true;
    }

    private sealed class RangeUnavailable : Exception;
}
