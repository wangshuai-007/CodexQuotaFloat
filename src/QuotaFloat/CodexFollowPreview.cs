using System.Text.Json;
using System.Windows;
using System.Windows.Interop;

namespace QuotaFloat;

internal static class CodexFollowPreview
{
    internal static void Run(List<string> report)
    {
        foreach (var enabled in new[] { false, true })
        {
            var options = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(new AppSettings { FollowCodex = enabled }))!;
            var window = new SettingsWindow(options, "fixture-key");
            if (window.FollowCodexOption.IsChecked != enabled || options.FollowCodex != enabled)
                throw new InvalidOperationException("跟随Codex设置序列化与回显失败");
            window.Close();
            report.Add("通过：跟随Codex开关序列化及设置回显：" + enabled);
        }
        if (JsonSerializer.Deserialize<AppSettings>("{}")!.FollowCodex)
            throw new InvalidOperationException("旧设置不应自动开启跟随");
        report.Add("通过：旧设置默认关闭跟随，不突然隐藏独立浮窗");
        var probe = new Window();
        try
        {
            var handle = new WindowInteropHelper(probe).EnsureHandle();
            var area = NativePlacement.WorkArea(handle);
            var client = new Rect(area.Left, area.Top, Math.Min(600, area.Width), Math.Min(400, area.Height));
            var size = new Size(48, 296);
            var normal = ClientAttachment.ResolvePosition(handle, client, size, 1, new Point(50, 20));
            var clipped = ClientAttachment.ResolvePosition(handle, client, size, 1, new Point(-7, 20));
            var clippedArea = NativePlacement.IntersectingWorkArea(new Rect(area.Left - 7, area.Top + 20, size.Width, size.Height));
            var fallback = ClientAttachment.ResolvePosition(handle, client, size, 1, new Point(100000, 100000));
            if (normal != new Point(area.Left + 50, area.Top + 20) ||
                clippedArea is not { } work || !work.Contains(new Rect(clipped.X, clipped.Y, size.Width, size.Height)) ||
                !area.Contains(new Rect(fallback.X, fallback.Y, size.Width, size.Height)))
                throw new InvalidOperationException("附着位置应保留有效偏移，部分及完全出屏均应回到工作区");
            report.Add("通过：有效相对位置不变；左边缘只露出一截或完全出屏时回到工作区");
        }
        finally { probe.Close(); }
        foreach (var value in new[] { 0d, -120d })
        {
            var saved = new AppSettings { FollowOffsetX = value, FollowOffsetY = 80 };
            var restored = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(saved))!;
            if (restored.FollowOffsetX != value || restored.FollowOffsetY != 80)
                throw new InvalidOperationException("附着偏移必须保留零值和负值");
            report.Add("通过：相对附着位置序列化保留零值及负值：" + value);
        }
        if (!CodexClientWindows.IsClientProcess("Codex") || !CodexClientWindows.IsClientProcess("codex") ||
            CodexClientWindows.IsClientProcess("msedge") || CodexClientWindows.IsClientProcess("CodexQuotaFloat") ||
            !CodexClientWindows.IsClientClass("Chrome_WidgetWin_1") ||
            CodexClientWindows.IsClientClass("ConsoleWindowClass"))
            throw new InvalidOperationException("客户端识别须排除CLI控制台、浏览器和浮窗自身");
        report.Add("通过：客户端匹配排除普通浏览器、CLI控制台和浮窗自身");
        var paths = new[] { @"C:\Program Files\WindowsApps\OpenAI.Codex_26.1007.2314.0_x64__test\app\ChatGPT.exe",
            @"C:\Program Files\WindowsApps\OpenAI.ChatGPT_1.0_x64__test\app\ChatGPT.exe", @"C:\Other\ChatGPT.exe" };
        for (var i = 0; i < paths.Length; i++)
        {
            if (CodexClientWindows.IsClientIdentity("ChatGPT", paths[i]) != (i == 0))
                throw new InvalidOperationException("必须区分Codex安装包ChatGPT.exe与普通ChatGPT应用");
            report.Add("通过：Codex安装包身份匹配及普通ChatGPT排除：" + i);
        }
    }
}
