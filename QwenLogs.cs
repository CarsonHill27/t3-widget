using System.IO;
using System.Text.Json;

namespace T3Widget;

/// <summary>Reads Qwen Code's token-usage logs. Parsed files are kept until their timestamp or size changes.
/// Not safe to share between threads: each reader keeps its own.</summary>
public sealed class QwenLogs(string qwenHome)
{
    private sealed record Entry(DateTime WrittenUtc, long Length, Dictionary<(string Session, string Day), TokenBucket> Usage);

    private readonly Dictionary<string, Entry> _files = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Qwen Code's folder: the one given, else QWEN_HOME, else inside a made-up T3CODE_HOME, else the user's own.</summary>
    public static string ResolveHome(string t3Home, string? qwenHome = null) =>
        qwenHome is { Length: > 0 } custom ? custom
        : Environment.GetEnvironmentVariable("QWEN_HOME") is { Length: > 0 } env ? env
        // Made-up test data: keep away from the real token logs.
        : Environment.GetEnvironmentVariable("T3CODE_HOME") is { Length: > 0 } ? Path.Combine(t3Home, ".qwen")
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".qwen");

    /// <summary>The log files there are now. Forgets any that have gone.</summary>
    public IReadOnlyList<string> Files()
    {
        string[] files = [];
        try
        {
            var dir = Path.Combine(qwenHome, "usage");
            if (Directory.Exists(dir)) files = Directory.GetFiles(dir, "token-usage-*.jsonl");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        foreach (var gone in _files.Keys.Except(files, StringComparer.OrdinalIgnoreCase).ToList()) _files.Remove(gone);
        return files;
    }

    /// <summary>One file's tokens per session and local day. A locked file gives its last good totals.</summary>
    public IReadOnlyDictionary<(string Session, string Day), TokenBucket> Load(string file)
    {
        var kept = _files.GetValueOrDefault(file);
        try
        {
            var info = new FileInfo(file);
            var (written, length) = (info.LastWriteTimeUtc, info.Length);
            if (kept is not null && kept.WrittenUtc == written && kept.Length == length) return kept.Usage;

            var usage = new Dictionary<(string Session, string Day), TokenBucket>();
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line) AddLine(usage, line);
            _files[file] = new Entry(written, length, usage);
            return usage;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return kept?.Usage ?? [];
        }
    }

    private static void AddLine(Dictionary<(string Session, string Day), TokenBucket> usage, string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return;
        try
        {
            using var doc = JsonDocument.Parse(line);
            var o = doc.RootElement;
            if (o.ValueKind != JsonValueKind.Object) return;
            var day = T3Data.Text(o, "localDate") ?? (T3Data.ParseDate(T3Data.Text(o, "timestamp")) is { } at ? T3Data.DayKey(at) : null);
            if (day is null) return;
            usage.AddTo((T3Data.Text(o, "sessionId") ?? "", day), TokenBucket.From(
                T3Data.Num(o, "inputTokens"), T3Data.Num(o, "cachedTokens"), 0,
                T3Data.Num(o, "outputTokens"), T3Data.Num(o, "thoughtsTokens"), T3Data.Num(o, "apiDurationMs")));
        }
        catch (JsonException) { } // A half-written last line is picked up next time.
    }
}
