using System.Net;
using System.Text.Json;
using QuotaFloat.Core;

internal static class CpaPriorityTests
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
        static AccountQuota Row(string id, int value) => new(id, id, "Team", null, null, null, null)
            { CpaPriority = value, CpaPriorityTarget = id + ".json" };
        var a = Row("a", 12);
        var b = Row("b", 5);
        var c = Row("c", 0);
        Check(CpaPriority.Sort([c, a, b]).Select(row => row.Id).SequenceEqual(["a", "b", "c"]), "按 CPA 优先级从高到低显示");
        Check(CpaPriority.Move([a, b, c], "c", 1) is [{ Id: "c", Value: > 5 and < 12 }], "有空位只写被移动的账号");
        var equal = new[] { a with { CpaPriority = 5 }, b, c };
        var moves = CpaPriority.Move(equal, "c", 1)!;
        var final = equal.Select(row => row with { CpaPriority = moves.FirstOrDefault(change => change.Id == row.Id)?.Value ?? row.CpaPriority }).ToArray();
        Check(moves.Count == 2 && CpaPriority.Sort(final).Select(row => row.Id).SequenceEqual(["a", "c", "b"]),
            "同优先级夹层只调整必要相邻账号，读回顺序正确");
        Check(CpaPriority.Move([a with { CpaPriority = int.MaxValue }, b], "b", 0) is { Count: 2 },
            "最高整数仍可通过调整相邻账号移动");
        Check(CpaPriority.Move([a with { CpaPriority = int.MaxValue, CpaPriorityTarget = null }, b], "b", 0) is null,
            "不可修改的账号不会被纳入改写");

        foreach (var modern in new[] { true, false })
        {
            var priority = 5;
            var patches = 0;
            var ignoreWrite = false;
            var prefix = modern ? "/v8/management/" : "/v0/management/";
            var path = modern ? "credentials" : "auth-files";
            static HttpResponseMessage Response(object value) => new(HttpStatusCode.OK)
                { Content = new StringContent(JsonSerializer.Serialize(value)) };
            using var client = new HttpClient(new FakeHandler(async request =>
            {
                var url = request.RequestUri!.AbsolutePath;
                if (url == prefix + path && request.Method == HttpMethod.Get)
                    return Response(new { files = new[] { new { name = "b.json", id = "unique-b", auth_index = "b", provider = "codex", priority } } });
                if (request.Method == HttpMethod.Post && url.EndsWith("api-call", StringComparison.Ordinal))
                    return Response(new { status_code = 200, body = new { } });
                patches++;
                using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync());
                var body = json.RootElement;
                Check(request.Method == HttpMethod.Patch && url == prefix + path + "/fields" &&
                    request.Headers.Authorization?.Parameter == "fixture" && body.EnumerateObject().Count() == 2 &&
                    body.GetProperty("name").GetString() == "unique-b", "PATCH 只更新指定凭据的 priority");
                if (!ignoreWrite) priority = body.GetProperty("priority").GetInt32();
                return Response(new { status = "ok" });
            }));
            var source = new CpaQuotaSource(client, $"http://localhost:8317{prefix}", "fixture");
            Check((await source.ReadAsync(default)).Single().CpaPriority == 5 && patches == 0, "读取优先级不修改 CPA");
            Check(await source.WritePrioritiesAsync([new("b", "unique-b", 4, 7)], default) is not null && patches == 0,
                "优先级已被外部更改时不覆盖");
            Check(await source.WritePrioritiesAsync([new("b", "unique-b", 5, 7)], default) is null && priority == 7, "写回后读回确认");
            ignoreWrite = true;
            Check(await source.WritePrioritiesAsync([new("b", "unique-b", 7, 8)], default) is not null, "读回未生效不报成功");
        }
        return passed;
    }
}
