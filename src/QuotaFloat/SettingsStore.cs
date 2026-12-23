using System.Text.Json;
using QuotaFloat.Core;

namespace QuotaFloat;

/// <summary>仅保存界面选项和CPA地址；管理密钥不会写入文件。</summary>
public sealed class AppSettings
{
    public bool UseDemo { get; set; } = true;
    public bool UseLocalAuth { get; set; }
    public string LocalAuthPath { get; set; } = "";
    public bool AlwaysOnTop { get; set; } = true;
    public bool DockToEdge { get; set; } = true;
    public bool ReducedMotion { get; set; }
    /// <summary>跟随Codex桌面主窗口显示/隐藏；默认关闭，CLI不参与联动。</summary>
    public bool FollowCodex { get; set; }
    /// <summary>附着位置相对客户端左上角的水平偏移，单位为客户端96DPI逻辑像素；空值使用默认位置。</summary>
    public double? FollowOffsetX { get; set; }
    /// <summary>附着位置相对客户端左上角的垂直偏移，单位为客户端96DPI逻辑像素；空值使用默认位置。</summary>
    public double? FollowOffsetY { get; set; }
    /// <summary>水位显示：0=5小时额度；1=7天额度；2=左5小时、右7天。</summary>
    public QuotaDisplayMode QuotaDisplay { get; set; } = QuotaDisplayMode.FiveHour;
    public int DemoCount { get; set; } = 3;
    public int RefreshSeconds { get; set; } = 60;
    public DateTimeOffset? FastAutoOffAt { get; set; }
    public string TrafficSnapshotUrl { get; set; } = "";
    public bool UseKeeper { get; set; }
    public string KeeperUrl { get; set; } = "";
    public bool AllowKeeperLanHttp { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public string KeeperPassword { get; set; } = "";
    public List<string> AccountOrder { get; set; } = [];
    public Dictionary<string, string[]> QuotaExclusions { get; set; } = [];
    public bool SortAccountsByCpaPriority { get; set; }
    public string ManagementUrl { get; set; } = "http://127.0.0.1:8317/v8/management";
    public double? Left { get; set; }
    public double? Top { get; set; }
}

/// <summary>原子保存本地设置；异常交给界面处理，不隐藏损坏配置。</summary>
public static class SettingsStore
{
    public static string PathName { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexQuotaFloat", "settings.json");

    /// <summary>首次启动使用演示；损坏或不可读文件返回默认值并提示。</summary>
    public static (AppSettings Settings, string? Warning) Load()
    {
        if (!File.Exists(PathName)) return (new(), null);
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(PathName))
                ?? throw new JsonException();
            settings.DemoCount = Math.Clamp(settings.DemoCount, 0, 100);
            settings.RefreshSeconds = RefreshInterval.Clamp(settings.RefreshSeconds);
            if (!Enum.IsDefined(settings.QuotaDisplay)) settings.QuotaDisplay = QuotaDisplayMode.FiveHour;
            settings.AccountOrder = (settings.AccountOrder ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
            settings.QuotaExclusions ??= [];
            if (settings.Left is { } x && !double.IsFinite(x)) settings.Left = null;
            if (settings.Top is { } y && !double.IsFinite(y)) settings.Top = null;
            if (settings.FollowOffsetX is not { } dx || !double.IsFinite(dx) ||
                settings.FollowOffsetY is not { } dy || !double.IsFinite(dy))
                settings.FollowOffsetX = settings.FollowOffsetY = null;
            return (settings, null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return (new(), "本地设置无法读取，已使用默认演示设置；请检查设置文件权限或格式。");
        }
    }

    /// <summary>UTF-8无BOM写入后原子替换；不包含任何账号凭据。</summary>
    public static void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        var temporary = PathName + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }),
            new System.Text.UTF8Encoding(false));
        File.Move(temporary, PathName, true);
    }
}
