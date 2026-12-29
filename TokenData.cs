using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace T3Widget;

/// <summary>Tokens burned in one slice of time, split into parts that never overlap:
/// fresh input, cache writes, cache reads, output and thinking. Thinking is part of the
/// provider's own output total, and cached tokens are part of the provider's input total,
/// so every reader normalises before adding. Total is the sum of the five parts.</summary>
public struct TokenBucket
{
    public long Input;
    public long CacheWrite;
    public long CacheRead;
    public long Output;
    public long Thinking;
    public int Calls;
    public long DurationMs;

    public readonly long Total => Input + CacheWrite + CacheRead + Output + Thinking;
    public readonly long Part(int index) => index switch
    {
        0 => Input, 1 => CacheWrite, 2 => CacheRead, 3 => Output, 4 => Thinking, _ => 0,
    };
    public void Add(TokenBucket o)
    {
        Input += o.Input; CacheWrite += o.CacheWrite; CacheRead += o.CacheRead;
        Output += o.Output; Thinking += o.Thinking; Calls += o.Calls; DurationMs += o.DurationMs;
    }
    public static TokenBucket operator +(TokenBucket a, TokenBucket b) { a.Add(b); return a; }
}

/// <summary>One thread's token burn, with per-day buckets for the trend chart.</summary>
public sealed class ThreadTokens
{
    public required string Title { get; init; }
    public required string Provider { get; init; }
    public TokenBucket Today { get; init; }
    public TokenBucket AllTime { get; init; }
    public IReadOnlyDictionary<string, TokenBucket> Days { get; init; } = new Dictionary<string, TokenBucket>();
}

/// <summary>Everything the usage window shows. Built from T3 Code's own per-turn projection so
/// the numbers match what T3 reports; <see cref="Scanned"/>/<see cref="Files"/> drive the progress
/// line while the (small) Qwen logs are still being read.</summary>
public sealed class TokenReport
{
    public IReadOnlyList<ThreadTokens> Threads { get; init; } = [];
    /// <summary>Qwen sessions that don't map to a T3 thread. Already included in the provider
    /// totals; kept here only for reference.</summary>
    public TokenBucket Other { get; init; }
    public string? OtherProvider { get; init; }
    public IReadOnlyDictionary<string, TokenBucket> ProviderTotals { get; init; } = new Dictionary<string, TokenBucket>();
    /// <summary>Per-day totals for the last <see cref="TokenData.TrendDays"/> days, keyed "yyyy-MM-dd".</summary>
    public IReadOnlyDictionary<string, TokenBucket> Days { get; init; } = new Dictionary<string, TokenBucket>();
    /// <summary>Local date the report is anchored to, "yyyy-MM-dd", for the trend chart.</summary>
    public string TodayKey { get; init; } = "";
    public int Scanned { get; init; }
    public int Files { get; init; }
    public bool Done { get; init; }
    public string? Error { get; init; }
}

/// <summary>Reads token usage straight from T3 Code's SQLite projection, which already holds a
/// normalised <c>turnTokenUsage</c> for every turn of every visible thread, plus Qwen Code's own
/// usage logs (Qwen reports no usage in the DB). Read-only, no network, and no per-thread file
/// scanning, so it stays fast no matter how many threads exist.</summary>
public sealed class TokenData
{
    public const int TrendDays = 14;

    private readonly string home;
    // Parsed Qwen log files, kept until the file's timestamp or size changes.
    private readonly Dictionary<string, FileSums> _files = [];
    private readonly Dictionary<string, CacheEntry> _cache = [];

    public TokenData(string home) => this.home = home;

    private string DbPath => Path.Combine(home, "userdata", "statev2.sqlite");

    /// <summary>Where Qwen Code writes its token-usage logs, mirroring T3Data's own resolution.</summary>
    private static string QwenUsage(string home)
    {
        var qwenHome = Environment.GetEnvironmentVariable("QWEN_HOME") is { Length: > 0 } env ? env
            : Environment.GetEnvironmentVariable("T3CODE_HOME") is { Length: > 0 } ? Path.Combine(home, ".qwen")
            : T3Data.DefaultQwenHome;
        return Path.Combine(qwenHome, "usage");
    }

    private SqliteConnection OpenDb()
    {
        var conn = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = DbPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 5,
        }.ToString());
        conn.Open();
        return conn;
    }

    /// <summary>Sums every visible thread's tokens. Claude, Codex and Antigravity come from T3's
    /// per-turn projection; Qwen (which records no usage there) is read from its own logs and mapped
    /// back to threads by native session id. <paramref name="onPartial"/> is called as sources finish
    /// so the window can fill in while the Qwen logs are still being read.</summary>
    public TokenReport Read(DateTimeOffset now, Action<TokenReport>? onPartial)
    {
        var b = new Builder { TodayKey = now.ToLocalTime().Date.ToString("yyyy-MM-dd") };
        try
        {
            var cache = ReadCache();
            var qwenName = Find(cache, "qwen")?.DisplayName ?? "Qwen";
            b.OtherProvider = qwenName;

            var (titles, turns, qwenNative) = ReadDb();
            b.Files = 1; // the DB projection counts as one source; Qwen files are added below.

            foreach (var turn in turns)
            {
                var provider = turn.Instance.Length > 0 ? Name(cache, turn.Instance)
                    : turn.Provider.Length > 0 ? turn.Provider : "Unknown";
                var st = b.State(turn.ThreadId, titles.TryGetValue(turn.ThreadId, out var t) ? t : turn.Title);
                Add(st.Days, DayOf(turn.StartedAt, b.TodayKey),
                    turn.Fresh, turn.Write, turn.Read, turn.Out, turn.Think, 1, 0);
                AddTo(st.ByProvider, provider, turn.Bucket);
                AddTo(b.ProviderTotals, provider, turn.Bucket);
                b.Scanned++;
            }
            onPartial?.Invoke(Build(b));

            // Qwen turns carry no usage in the DB, so read Qwen's own logs and attach each session
            // to the thread whose provider thread holds that native session id.
            var qwenFiles = ListFiles(QwenUsage(home), "token-usage-*.jsonl");
            b.Files += qwenFiles.Count;
            foreach (var file in qwenFiles)
            {
                var sums = Load(file);
                b.Scanned++;
                if (sums?.Sessions is { } sessions)
                    foreach (var (sessionId, session) in sessions)
                    {
                        var total = TotalOf(session);
                        if (byNativeOk(qwenNative, titles, sessionId, out var owner))
                        {
                            var st = b.State(owner, titles[owner]);
                            AddDays(st.Days, session.Days);
                            AddTo(st.ByProvider, qwenName, total);
                        }
                        else AddDays(b.OtherDays, session.Days);
                        // Counted exactly once here, mapped or not; Build() does not add Other again.
                        AddTo(b.ProviderTotals, qwenName, total);
                    }
                onPartial?.Invoke(Build(b));
            }

            return Build(b, done: true);
        }
        catch (Exception e)
        {
            return new TokenReport { Error = e.Message, Done = true, Scanned = b.Scanned, Files = b.Files };
        }
    }

    private static bool byNativeOk(Dictionary<string, string> qwenNative, Dictionary<string, string> titles,
        string sessionId, out string owner)
    {
        if (qwenNative.TryGetValue(sessionId, out var candidate) && titles.ContainsKey(candidate))
        {
            owner = candidate;
            return true;
        }
        owner = "";
        return false;
    }

    private static string DayOf(string? startedAt, string fallbackDay) =>
        T3Data.ParseDate(startedAt)?.ToLocalTime().ToString("yyyy-MM-dd") ?? fallbackDay;

    /// <summary>One DB turn's normalised usage. T3's <c>inputTokens</c> already includes cached
    /// reads and cache writes, so fresh input is what's left after subtracting both.</summary>
    private readonly record struct Turn(
        string ThreadId, string? Title, string Instance, string Provider, string? StartedAt,
        long Fresh, long Write, long Read, long Out, long Think)
    {
        public readonly TokenBucket Bucket => new()
        {
            Input = Fresh, CacheWrite = Write, CacheRead = Read, Output = Out, Thinking = Think, Calls = 1,
        };
    }

    /// <summary>Reads thread titles, every non-Qwen turn's usage and the Qwen native-id map in one
    /// connection. Deleted and archived threads are excluded, matching T3's own visible list.</summary>
    private (Dictionary<string, string> Titles, List<Turn> Turns, Dictionary<string, string> QwenNative) ReadDb()
    {
        var titles = new Dictionary<string, string>(StringComparer.Ordinal);
        var turns = new List<Turn>();
        var qwenNative = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(DbPath)) return (titles, turns, qwenNative);
        try
        {
            using var db = OpenDb();

            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT thread_id, title FROM orchestration_v2_projection_threads
                    WHERE deleted_at IS NULL AND archived_at IS NULL
                    """;
                using var read = cmd.ExecuteReader();
                while (read.Read())
                    titles[read.GetString(0)] = read.IsDBNull(1) ? "" : read.GetString(1);
            }

            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT
                      p.thread_id, t.title, pt.provider_instance_id, pt.provider, p.started_at,
                      json_extract(p.payload_json, '$.turnTokenUsage.inputTokens'),
                      json_extract(p.payload_json, '$.turnTokenUsage.outputTokens'),
                      json_extract(p.payload_json, '$.turnTokenUsage.cachedInputTokens'),
                      json_extract(p.payload_json, '$.turnTokenUsage.cacheCreationTokens'),
                      json_extract(p.payload_json, '$.turnTokenUsage.reasoningTokens')
                    FROM orchestration_v2_projection_provider_turns p
                    JOIN orchestration_v2_projection_provider_threads pt ON pt.provider_thread_id = p.provider_thread_id
                    JOIN orchestration_v2_projection_threads t ON t.thread_id = p.thread_id
                    WHERE t.deleted_at IS NULL AND t.archived_at IS NULL
                      AND pt.provider NOT LIKE '%qwen%'
                    """;
                using var read = cmd.ExecuteReader();
                while (read.Read())
                {
                    long input = read.IsDBNull(5) ? 0 : read.GetInt64(5);
                    long output = read.IsDBNull(6) ? 0 : read.GetInt64(6);
                    long cached = read.IsDBNull(7) ? 0 : read.GetInt64(7);
                    long cWrite = read.IsDBNull(8) ? 0 : read.GetInt64(8);
                    long reasoning = read.IsDBNull(9) ? 0 : read.GetInt64(9);
                    if (input == 0 && output == 0 && cached == 0 && cWrite == 0 && reasoning == 0) continue;
                    var think = Math.Clamp(reasoning, 0, output);
                    turns.Add(new Turn(
                        read.GetString(0),
                        read.IsDBNull(1) ? null : read.GetString(1),
                        read.IsDBNull(2) ? "" : read.GetString(2),
                        read.IsDBNull(3) ? "" : read.GetString(3),
                        read.IsDBNull(4) ? null : read.GetString(4),
                        Math.Max(0, input - cached - cWrite), cWrite, cached, output - think, think));
                }
            }

            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT pt.thread_id, json_extract(pt.payload_json, '$.nativeThreadRef.nativeId')
                    FROM orchestration_v2_projection_provider_threads pt
                    WHERE pt.provider LIKE '%qwen%'
                    """;
                using var read = cmd.ExecuteReader();
                while (read.Read())
                    if (!read.IsDBNull(1) && read.GetString(1) is { Length: > 0 } nativeId)
                        qwenNative.TryAdd(nativeId, read.GetString(0));
            }
        }
        catch (SqliteException) { }
        return (titles, turns, qwenNative);
    }

    private static List<string> ListFiles(string dir, string pattern)
    {
        try
        {
            if (!Directory.Exists(dir)) return [];
            return Directory.EnumerateFiles(dir, pattern).Order().ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    // ---- Cache files: provider display names ----

    private sealed record CacheMeta(string InstanceId, string? DisplayName, string? GroupKey);
    private sealed record CacheEntry(DateTime Written, CacheMeta? Meta);

    private Dictionary<string, CacheMeta> ReadCache()
    {
        var result = new Dictionary<string, CacheMeta>(StringComparer.OrdinalIgnoreCase);
        var dir = Path.Combine(home, "caches");
        if (!Directory.Exists(dir)) return result;
        foreach (var file in Directory.EnumerateFiles(dir, "*.json").Order())
        {
            try
            {
                var written = File.GetLastWriteTimeUtc(file);
                if (_cache.TryGetValue(file, out var seen) && seen.Written == written)
                {
                    if (seen.Meta is { } m) result[m.InstanceId] = m;
                    continue;
                }
                using var doc = JsonDocument.Parse(T3Data.ReadShared(file));
                var root = doc.RootElement;
                var instance = T3Data.Text(root, "instanceId");
                CacheMeta? meta = instance is null ? null
                    : new CacheMeta(instance, T3Data.Text(root, "displayName"),
                        root.TryGetProperty("continuation", out var c) && c.ValueKind == JsonValueKind.Object ? T3Data.Text(c, "groupKey") : null);
                _cache[file] = new CacheEntry(written, meta);
                if (meta is not null) result[meta.InstanceId] = meta;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
            {
                if (_cache.TryGetValue(file, out var seen) && seen.Meta is { } m) result[m.InstanceId] = m;
            }
        }
        return result;
    }

    private static CacheMeta? Find(Dictionary<string, CacheMeta> cache, string kind) =>
        cache.Values.FirstOrDefault(m => m.InstanceId.Contains(kind, StringComparison.OrdinalIgnoreCase));

    private static string Name(Dictionary<string, CacheMeta> cache, string instance) =>
        cache.TryGetValue(instance, out var m) ? m.DisplayName ?? m.InstanceId : instance;

    // ---- Qwen log parsing, cached by timestamp and size ----

    private sealed class DaySums
    {
        public long Fresh, Write, Read, Out, Think;
        public int Calls;
        public long Ms;
        public TokenBucket Bucket => new()
        {
            Input = Fresh, CacheWrite = Write, CacheRead = Read, Output = Out, Thinking = Think, Calls = Calls, DurationMs = Ms,
        };
    }

    private sealed record FileSums(DateTime WrittenUtc, long Length, Dictionary<string, DaySums> Days, Dictionary<string, FileSums>? Sessions);

    private FileSums? Load(string file)
    {
        DateTime writtenUtc; long length;
        try
        {
            var info = new FileInfo(file);
            writtenUtc = info.LastWriteTimeUtc;
            length = info.Length;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return _files.TryGetValue(file, out var kept) ? kept : null;
        }
        if (_files.TryGetValue(file, out var entry) && entry.WrittenUtc == writtenUtc && entry.Length == length)
            return entry;

        var days = new Dictionary<string, DaySums>();
        var sessions = new Dictionary<string, FileSums>();
        try
        {
            var fallbackDay = File.GetLastWriteTime(file).ToString("yyyy-MM-dd");
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            string? line;
            while ((line = reader.ReadLine()) is not null) AddQwen(days, sessions, fallbackDay, line);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Locked or being rewritten: keep the last good buckets for this file.
            return _files.TryGetValue(file, out var kept) ? kept : null;
        }
        var sums = new FileSums(writtenUtc, length, days, sessions);
        _files[file] = sums;
        return sums;
    }

    private static void AddQwen(Dictionary<string, DaySums> days, Dictionary<string, FileSums> sessions, string fallbackDay, string line)
    {
        if (line.Trim().Length == 0) return;
        JsonElement obj;
        try { using var doc = JsonDocument.Parse(line); obj = doc.RootElement.Clone(); }
        catch (JsonException) { return; }
        if (obj.ValueKind != JsonValueKind.Object) return;
        var session = T3Data.Text(obj, "sessionId");
        if (session is null) return;
        // Qwen counts cached tokens inside its input total, and thinking inside its output.
        var input = T3Data.Num(obj, "inputTokens");
        var cached = T3Data.Num(obj, "cachedTokens");
        var output = T3Data.Num(obj, "outputTokens");
        var think = Math.Clamp(T3Data.Num(obj, "thoughtsTokens"), 0, output);
        var ms = T3Data.Num(obj, "apiDurationMs");
        var day = T3Data.Text(obj, "localDate")
            ?? T3Data.ParseDate(T3Data.Text(obj, "timestamp"))?.ToLocalTime().ToString("yyyy-MM-dd") ?? fallbackDay;
        Add(days, day, Math.Max(0, input - cached), 0, cached, output - think, think, 1, ms);
        if (!sessions.TryGetValue(session, out var file)) sessions[session] = file = new FileSums(default, 0, [], null);
        Add(file.Days, day, Math.Max(0, input - cached), 0, cached, output - think, think, 1, ms);
    }

    private static void Add(Dictionary<string, DaySums> days, string day, long fresh, long write, long read, long output, long think, int calls, long ms)
    {
        if (!days.TryGetValue(day, out var sums)) days[day] = sums = new DaySums();
        sums.Fresh += fresh; sums.Write += write; sums.Read += read;
        sums.Out += output; sums.Think += think; sums.Calls += calls; sums.Ms += ms;
    }

    private static void AddDays(Dictionary<string, DaySums> target, Dictionary<string, DaySums> source)
    {
        foreach (var (day, sums) in source)
        {
            if (!target.TryGetValue(day, out var into)) target[day] = into = new DaySums();
            into.Fresh += sums.Fresh; into.Write += sums.Write; into.Read += sums.Read;
            into.Out += sums.Out; into.Think += sums.Think; into.Calls += sums.Calls; into.Ms += sums.Ms;
        }
    }

    private static TokenBucket TotalOf(FileSums sums)
    {
        var total = new TokenBucket();
        foreach (var (_, day) in sums.Days) total += day.Bucket;
        return total;
    }

    private static void AddTo(Dictionary<string, TokenBucket> totals, string provider, TokenBucket bucket)
    {
        totals.TryGetValue(provider, out var total);
        totals[provider] = total + bucket;
    }

    // ---- Report building ----

    private sealed class Builder
    {
        public string TodayKey = "";
        public Dictionary<string, ThreadState> Threads = [];
        public Dictionary<string, TokenBucket> ProviderTotals = [];
        public Dictionary<string, DaySums> OtherDays = [];
        public string? OtherProvider;
        public int Scanned;
        public int Files;

        public ThreadState State(string threadId, string? title)
        {
            if (!Threads.TryGetValue(threadId, out var st))
                Threads[threadId] = st = new ThreadState { Title = title ?? "" };
            else if (st.Title.Length == 0 && !string.IsNullOrEmpty(title))
                st.Title = title!;
            return st;
        }
    }

    private sealed class ThreadState
    {
        public string Title = "";
        public Dictionary<string, DaySums> Days = [];
        public Dictionary<string, TokenBucket> ByProvider = [];
    }

    private TokenReport Build(Builder b, bool done = false)
    {
        var threads = new List<ThreadTokens>(b.Threads.Count);
        foreach (var t in b.Threads.Values)
        {
            var all = new TokenBucket();
            var days = new Dictionary<string, TokenBucket>(t.Days.Count);
            foreach (var (day, sums) in t.Days)
            {
                all += sums.Bucket;
                days[day] = sums.Bucket;
            }
            if (all.Total <= 0) continue;
            var provider = t.ByProvider.Count == 0 ? "" : t.ByProvider.MaxBy(x => x.Value.Total).Key;
            threads.Add(new ThreadTokens
            {
                Title = t.Title.Length > 0 ? t.Title : "(untitled)",
                Provider = provider,
                Today = t.Days.TryGetValue(b.TodayKey, out var todaySums) ? todaySums.Bucket : default,
                AllTime = all,
                Days = days,
            });
        }

        var providerTotals = new Dictionary<string, TokenBucket>(b.ProviderTotals);
        var other = new TokenBucket();
        foreach (var (_, sums) in b.OtherDays) other += sums.Bucket;
        // Unmapped Qwen sessions were already added to the Qwen provider total while reading; Other
        // is surfaced for reference only and is deliberately not added a second time.

        var trend = new Dictionary<string, TokenBucket>();
        foreach (var set in b.Threads.Values.Select(t => t.Days).Concat([b.OtherDays]))
            foreach (var (day, sums) in set)
                AddTo(trend, day, sums.Bucket);
        if (DateTime.TryParse(b.TodayKey, out var today))
        {
            var cutoff = today.AddDays(-(TrendDays - 1)).ToString("yyyy-MM-dd");
            foreach (var day in trend.Keys.Where(k => string.CompareOrdinal(k, cutoff) < 0).ToList())
                trend.Remove(day);
        }

        return new TokenReport
        {
            Threads = threads,
            Other = other,
            OtherProvider = b.OtherProvider,
            ProviderTotals = providerTotals,
            Days = trend,
            TodayKey = b.TodayKey,
            Scanned = b.Scanned,
            Files = b.Files,
            Done = done,
        };
    }
}