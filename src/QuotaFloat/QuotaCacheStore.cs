using System.Diagnostics;
using System.Text.Json;
using QuotaFloat.Core;

namespace QuotaFloat;

internal static class QuotaCacheStore
{
    private static string CachePath => Path.Combine(Path.GetDirectoryName(SettingsStore.PathName)!, "quota-cache.json");
    private sealed record CacheFile(string Source, Dictionary<string, QuotaSample> Samples);

    internal static Dictionary<string, QuotaSample> Load(string source)
    {
        try
        {
            if (!File.Exists(CachePath)) return new(StringComparer.Ordinal);
            var stored = JsonSerializer.Deserialize<CacheFile>(File.ReadAllText(CachePath));
            if (stored?.Source == source && stored.Samples is not null)
                return stored.Samples.Where(entry => entry.Value?.AdditionalWindows is not null).ToDictionary();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        { Trace.TraceWarning("无法读取本地额度缓存：{0}", error.GetType().Name); }
        return new(StringComparer.Ordinal);
    }

    internal static void Save(string source, Dictionary<string, QuotaSample> samples)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
            var temporary = CachePath + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(new CacheFile(source, samples)));
            File.Move(temporary, CachePath, true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        { Trace.TraceWarning("无法保存本地额度缓存：{0}", error.GetType().Name); }
    }
}
