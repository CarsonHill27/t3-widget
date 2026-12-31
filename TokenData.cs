using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace T3Widget;

/// <summary>Tokens burned in one slice of time, split into parts that never overlap:
/// fresh input, cache writes, cache reads, output and thinking.</summary>
public record struct TokenBucket
{
    public long Input { get; set; }
    public long CacheWrite { get; set; }
    public long CacheRead { get; set; }
    public long Output { get; set; }
    public long Thinking { get; set; }
    public int Calls { get; set; }
    public long DurationMs { get; set; }

    public readonly long Total => Input + CacheWrite + CacheRead + Output + Thinking;

    /// <summary>One call, from a provider's own totals: cached tokens sit inside its input, and thinking inside its output.</summary>
    public static TokenBucket From(long input, long cacheRead, long cacheWrite, long output, long thinking, long durationMs = 0)
    {
        thinking = Math.Clamp(thinking, 0, Math.Max(0, output));
        return new()
        {
            Input = Math.Max(0, input - cacheRead - cacheWrite), CacheRead = cacheRead, CacheWrite = cacheWrite,
            Output = output - thinking, Thinking = thinking, Calls = 1, DurationMs = durationMs,
        };
    }

    public static TokenBucket operator +(TokenBucket a, TokenBucket b) => new()
    {
        Input = a.Input + b.Input, CacheWrite = a.CacheWrite + b.CacheWrite, CacheRead = a.CacheRead + b.CacheRead,
        Output = a.Output + b.Output, Thinking = a.Thinking + b.Thinking, Calls = a.Calls + b.Calls,
        DurationMs = a.DurationMs + b.DurationMs,
    };
}

internal static class TokenSums
{
    /// <summary>Adds to the bucket under <paramref name="key"/>, starting it if there isn't one.</summary>
    public static void AddTo<TKey>(this Dictionary<TKey, TokenBucket> sums, TKey key, TokenBucket bucket) where TKey : notnull
    {
        ref var sum = ref CollectionsMarshal.GetValueRefOrAddDefault(sums, key, out _);
        sum += bucket;
    }
}

/// <summary>One thread's token burn.</summary>
public sealed record ThreadTokens(string Title, string Provider, TokenBucket Today, TokenBucket AllTime);

/// <summary>Everything the usage window shows. <see cref="Scanned"/> and <see cref="Sources"/> count
/// the database and each Qwen log, for the progress line.</summary>
public sealed class TokenReport
{
    public IReadOnlyList<ThreadTokens> Threads { get; init; } = [];
    public IReadOnlyDictionary<string, TokenBucket> ProviderTotals { get; init; } = new Dictionary<string, TokenBucket>();
    /// <summary>Totals for each of the last <see cref="TokenData.TrendDays"/> days that has any, keyed "yyyy-MM-dd".</summary>
    public IReadOnlyDictionary<string, TokenBucket> Days { get; init; } = new Dictionary<string, TokenBucket>();
    /// <summary>The local date the report was made, for the trend chart.</summary>
    public DateTime Today { get; init; }
    public int Scanned { get; init; }
    public int Sources { get; init; }
    public bool Done { get; init; }
    public string? Error { get; init; }
}

/// <summary>Totals token use per thread, provider and day. Claude, Codex and Antigravity come from the
/// <c>turnTokenUsage</c> T3 Code records for every turn. It records none for Qwen, so that comes from
/// Qwen Code's own logs. Archived threads count, because their tokens were still used.</summary>
public sealed class TokenData(string home, string? qwenHome = null)
{
    public const int TrendDays = 14;

    private readonly QwenLogs _qwenLogs = new(QwenLogs.ResolveHome(home, qwenHome));
    // Provider names by instance id, per cache file, for when T3 Code is halfway through rewriting one.
    private readonly Dictionary<string, (DateTime Written, string? Instance, string? Name)> _names = [];

    /// <summary>Builds the report. <paramref name="onPartial"/> gets what there is so far while the Qwen logs are read.</summary>
    public TokenReport Read(DateTimeOffset now, Action<TokenReport>? onPartial = null)
    {
        var b = new Builder(now.ToLocalTime().Date);
        try
        {
            var names = ReadNames();
            var qwenName = names.FirstOrDefault(n => n.Key.Contains("qwen", StringComparison.OrdinalIgnoreCase)).Value ?? "Qwen";
            var qwenFiles = _qwenLogs.Files();
            b.Sources = 1 + qwenFiles.Count;

            var qwenThreads = ReadDb(b, names, T3Data.DayKey(now));
            b.Scanned = 1;
            onPartial?.Invoke(b.Build());

            foreach (var file in qwenFiles)
            {
                // Sessions that don't belong to a thread still count towards Qwen's total.
                foreach (var ((session, day), bucket) in _qwenLogs.Load(file))
                    b.Add(qwenThreads.GetValueOrDefault(session), qwenName, day, bucket);
                b.Scanned++;
                onPartial?.Invoke(b.Build());
            }
            return b.Build(done: true);
        }
        catch (Exception e)
        {
            return new TokenReport { Error = e.Message, Done = true, Today = b.Today, Scanned = b.Scanned, Sources = b.Sources };
        }
    }

    /// <summary>Adds every turn T3 Code has usage for, and returns which thread each Qwen session belongs to.</summary>
    private Dictionary<string, string> ReadDb(Builder b, Dictionary<string, string> names, string today)
    {
        var qwenThreads = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var path = Path.Combine(home, "userdata", "statev2.sqlite");
        if (!File.Exists(path)) return qwenThreads;
        using var db = T3Data.OpenReadOnly(path, timeoutSeconds: 5);

        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "SELECT thread_id, title FROM orchestration_v2_projection_threads WHERE deleted_at IS NULL";
            using var read = cmd.ExecuteReader();
            while (read.Read()) b.Titles[read.GetString(0)] = read.GetString(1);
        }

        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = """
                SELECT p.thread_id, pt.provider_instance_id, pt.provider, p.started_at,
                       json_extract(p.payload_json, '$.turnTokenUsage.inputTokens'),
                       json_extract(p.payload_json, '$.turnTokenUsage.cachedInputTokens'),
                       json_extract(p.payload_json, '$.turnTokenUsage.cacheCreationTokens'),
                       json_extract(p.payload_json, '$.turnTokenUsage.outputTokens'),
                       json_extract(p.payload_json, '$.turnTokenUsage.reasoningTokens')
                FROM orchestration_v2_projection_provider_turns p
                JOIN orchestration_v2_projection_provider_threads pt ON pt.provider_thread_id = p.provider_thread_id
                JOIN orchestration_v2_projection_threads t ON t.thread_id = p.thread_id
                WHERE t.deleted_at IS NULL AND pt.provider NOT LIKE '%qwen%'
                """;
            using var read = cmd.ExecuteReader();
            long Count(int column) => read.IsDBNull(column) ? 0 : read.GetInt64(column);
            string? Words(int column) => read.IsDBNull(column) ? null : read.GetString(column);
            while (read.Read())
            {
                var bucket = TokenBucket.From(Count(4), Count(5), Count(6), Count(7), Count(8));
                if (bucket.Total == 0) continue;
                var provider = Words(1) is { Length: > 0 } instance ? names.GetValueOrDefault(instance, instance) : Words(2) ?? "Unknown";
                b.Add(read.GetString(0), provider, T3Data.ParseDate(Words(3)) is { } at ? T3Data.DayKey(at) : today, bucket);
            }
        }

        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = """
                SELECT json_extract(payload_json, '$.nativeThreadRef.nativeId'), thread_id
                FROM orchestration_v2_projection_provider_threads
                WHERE provider LIKE '%qwen%'
                """;
            using var read = cmd.ExecuteReader();
            while (read.Read())
                if (!read.IsDBNull(0) && !read.IsDBNull(1) && b.Titles.ContainsKey(read.GetString(1)))
                    qwenThreads.TryAdd(read.GetString(0), read.GetString(1));
        }
        return qwenThreads;
    }

    /// <summary>Each provider's display name, by instance id.</summary>
    private Dictionary<string, string> ReadNames()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dir = Path.Combine(home, "caches");
        if (!Directory.Exists(dir)) return result;
        foreach (var file in Directory.EnumerateFiles(dir, "*.json").Order())
        {
            try
            {
                var written = File.GetLastWriteTimeUtc(file);
                if (!_names.TryGetValue(file, out var seen) || seen.Written != written)
                {
                    using var doc = JsonDocument.Parse(T3Data.ReadShared(file));
                    var isObject = doc.RootElement.ValueKind == JsonValueKind.Object;
                    _names[file] = (written, isObject ? T3Data.Text(doc.RootElement, "instanceId") : null,
                        isObject ? T3Data.Text(doc.RootElement, "displayName") : null);
                }
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
            if (_names.TryGetValue(file, out var last) && last.Instance is { } instance) result[instance] = last.Name ?? instance;
        }
        return result;
    }

    private sealed class Builder(DateTime today)
    {
        public readonly DateTime Today = today;
        public readonly Dictionary<string, string> Titles = [];
        public int Scanned, Sources;
        private readonly Dictionary<string, Dictionary<string, TokenBucket>> _threadDays = [], _threadProviders = [];
        private readonly Dictionary<string, TokenBucket> _providers = [], _days = [];

        /// <summary>Counts one bucket everywhere it belongs. No thread means it only counts towards the totals.</summary>
        public void Add(string? threadId, string provider, string day, TokenBucket bucket)
        {
            _providers.AddTo(provider, bucket);
            _days.AddTo(day, bucket);
            if (threadId is null) return;
            if (!_threadDays.TryGetValue(threadId, out var days)) _threadDays[threadId] = days = [];
            days.AddTo(day, bucket);
            if (!_threadProviders.TryGetValue(threadId, out var providers)) _threadProviders[threadId] = providers = [];
            providers.AddTo(provider, bucket);
        }

        /// <summary>A copy of the totals so far, safe to hand to another thread.</summary>
        public TokenReport Build(bool done = false)
        {
            var todayKey = T3Data.DayKey(Today);
            var firstDay = T3Data.DayKey(Today.AddDays(1 - TrendDays));
            return new TokenReport
            {
                Threads = _threadDays.Select(t => new ThreadTokens(
                        Titles.GetValueOrDefault(t.Key) is { Length: > 0 } title ? title : "(untitled)",
                        _threadProviders[t.Key].MaxBy(p => p.Value.Total).Key,
                        t.Value.GetValueOrDefault(todayKey),
                        t.Value.Values.Aggregate((a, b) => a + b)))
                    .Where(t => t.AllTime.Total > 0).ToList(),
                ProviderTotals = new Dictionary<string, TokenBucket>(_providers),
                Days = _days.Where(d => string.CompareOrdinal(d.Key, firstDay) >= 0).ToDictionary(),
                Today = Today, Scanned = Scanned, Sources = Sources, Done = done,
            };
        }
    }
}
