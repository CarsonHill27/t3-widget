using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace T3Widget;

public enum AgentState { NeedsYou, Failed, Finished, Working, Background, Stopped }

public record Limit(string Label, double UsedPercent, DateTimeOffset? ResetsAt, double? WindowMinutes = null)
{
    /// <summary>Share of the window's time that had passed at <paramref name="at"/>, from 0 to 1.</summary>
    public double? Elapsed(DateTimeOffset at) =>
        ResetsAt is { } reset && WindowMinutes is > 0 and { } minutes
            ? Math.Clamp(1 - (reset - at).TotalMinutes / minutes, 0, 1) : null;

    /// <summary>When the limit runs out if use carries on at the average rate so far. Null if it lasts until the reset.</summary>
    public DateTimeOffset? RunsOut(DateTimeOffset checkedAt)
    {
        // Too early in the window, a rate is mostly noise.
        if (UsedPercent is < 20 or >= 100 || Elapsed(checkedAt) is not { } elapsed || elapsed < 0.1) return null;
        var spent = elapsed * WindowMinutes!.Value;
        var at = checkedAt.AddMinutes(spent * (100 - UsedPercent) / UsedPercent);
        return at < ResetsAt ? at : null;
    }
}
public record ProviderUsage(string Name, DateTimeOffset? CheckedAt, IReadOnlyList<Limit> Limits)
{
    /// <summary>The used-up window that resets last — the one keeping the provider from being used. Null when none is spent.</summary>
    public Limit? SpentLimit(DateTimeOffset now)
    {
        Limit? spent = null;
        foreach (var limit in Limits)
        {
            if (limit.UsedPercent < 100) continue;
            // Past its reset time: only T3 Code's next check can clear it, so it no longer holds the provider back.
            if (limit.ResetsAt is { } at && at <= now) continue;
            if (spent is null || limit.ResetsAt > spent.ResetsAt) spent = limit;
        }
        return spent;
    }

    /// <summary>Limits as drawn, never for totals: while any window is used up, every gauge shows as reached, so a capped weekly can't read as spare session usage.</summary>
    public IReadOnlyList<Limit> ShownLimits(DateTimeOffset now) =>
        SpentLimit(now) is null ? Limits : [.. Limits.Select(l => l with { UsedPercent = 100 })];
}
public record Agent(string Id, string Title, string Project, AgentState State, DateTimeOffset Since, bool Unseen);

/// <summary>Tokens local Qwen Code burned, summed from its usage JSONL logs, for today and across all time.</summary>
public record LocalTokenBurn(
    long TodayTotal,
    long TodayInput,
    long TodayOutput,
    long TodayCached,
    long TodayThoughts,
    int TodayRequests,
    long AllTimeTotal,
    long AllTimeInput,
    long AllTimeOutput,
    long AllTimeCached,
    long AllTimeThoughts,
    int AllTimeRequests,
    long TodayDurationMs = 0,
    long AllTimeDurationMs = 0);

/// <summary>Local Qwen Code usage and run state, inferred from T3 Code's own cache and database files.</summary>
public record LocalModelStatus(
    string Name,
    string? ModelName,
    bool Configured,
    bool ServerRunning,
    int ActiveRuns,
    int BackgroundTasks,
    int NeedsYou,
    int RunsToday,
    int TotalRuns,
    int FailedToday,
    long? ContextUsedTokens,
    long? ContextMaxTokens,
    DateTimeOffset? LastRunAt,
    LocalTokenBurn? Tokens = null)
{
    public bool InUse => ActiveRuns > 0 || BackgroundTasks > 0 || NeedsYou > 0;
}

public record Snapshot(IReadOnlyList<ProviderUsage> Usage, IReadOnlyList<Agent> Agents, bool T3Running, LocalModelStatus? LocalQwen = null);

/// <summary>Reads T3 Code's local files. Never writes to them and never opens a network connection.</summary>
public sealed class T3Data
{
    private readonly string home;
    private readonly string _qwenHome;

    public T3Data(string home, string? qwenHome = null)
    {
        this.home = home;
        _qwenHome = qwenHome is { Length: > 0 } custom ? custom
            : Environment.GetEnvironmentVariable("QWEN_HOME") is { Length: > 0 } env ? env
            // Synthetic test mode: keep tests away from the real user's token logs.
            : Environment.GetEnvironmentVariable("T3CODE_HOME") is { Length: > 0 }
                ? Path.Combine(home, ".qwen")
                : DefaultQwenHome;
    }

    public static string DefaultHome =>
        Environment.GetEnvironmentVariable("T3CODE_HOME") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".t3");

    public static string DefaultQwenHome =>
        Environment.GetEnvironmentVariable("QWEN_HOME") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".qwen");

    // Last good read per provider, for when T3 Code is halfway through rewriting a file.
    private readonly Dictionary<string, ProviderUsage> _lastUsage = [];
    private readonly Dictionary<string, DateTime> _readAt = [];
    private readonly Dictionary<string, QwenMeta> _lastQwenMeta = [];
    // Parsed token-usage JSONL per file, kept until the file's timestamp or size changes.
    private readonly Dictionary<string, TokenFile> _tokenFiles = [];

    private sealed record TokenFile(DateTime WrittenUtc, long Length, Dictionary<string, TokenSums> Days);

    private sealed class TokenSums
    {
        public long Total, Input, Output, Cached, Thoughts, DurationMs;
        public int Requests;
    }

    private sealed record QwenMeta(string Name, string? ModelName, bool Enabled);

    public Snapshot Read()
    {
        var usage = ReadUsage();
        var (agents, localQwen) = ReadDatabase(DateTimeOffset.UtcNow);
        return new Snapshot(usage, agents, IsRunning(), localQwen);
    }

    public IReadOnlyList<ProviderUsage> ReadUsage()
    {
        var result = new List<ProviderUsage>();
        var dir = Path.Combine(home, "caches");
        if (!Directory.Exists(dir)) return result;
        foreach (var file in Directory.EnumerateFiles(dir, "*.json").Order())
        {
            try
            {
                var written = File.GetLastWriteTimeUtc(file);
                if (_readAt.TryGetValue(file, out var seen) && seen == written)
                {
                    if (_lastUsage.TryGetValue(file, out var same)) result.Add(same);
                    continue;
                }
                using var doc = JsonDocument.Parse(ReadShared(file));
                _readAt[file] = written;
                _lastUsage.Remove(file);
                _lastQwenMeta.Remove(file);
                if (ParseUsage(doc.RootElement) is { } usage) _lastUsage[file] = usage;
                if (ParseQwenMeta(doc.RootElement) is { } meta) _lastQwenMeta[file] = meta;
            }
            catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
            if (_lastUsage.TryGetValue(file, out var last)) result.Add(last);
        }
        return result;
    }

    private static ProviderUsage? ParseUsage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (root.TryGetProperty("enabled", out var enabled) && enabled.ValueKind == JsonValueKind.False) return null;
        if (!root.TryGetProperty("usageLimits", out var usage) || usage.ValueKind != JsonValueKind.Object) return null;
        if (!usage.TryGetProperty("windows", out var windows) || windows.ValueKind != JsonValueKind.Array) return null;

        var limits = new List<Limit>();
        foreach (var w in windows.EnumerateArray())
            if (w.TryGetProperty("usedPercent", out var used) && used.ValueKind == JsonValueKind.Number)
                limits.Add(new Limit(Text(w, "label") ?? "Limit", used.GetDouble(), Date(w, "resetsAt"),
                    w.TryGetProperty("windowDurationMins", out var mins) && mins.ValueKind == JsonValueKind.Number ? mins.GetDouble() : null));
        if (limits.Count == 0) return null;
        return new ProviderUsage(Text(root, "displayName") ?? Text(root, "instanceId") ?? "Agent", Date(usage, "checkedAt"), limits);
    }

    /// <summary>Identifies a Qwen provider cache entry and pulls its name, default model and enabled flag.</summary>
    private static QwenMeta? ParseQwenMeta(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) return null;
        var instanceId = Text(root, "instanceId");
        var displayName = Text(root, "displayName");
        var isQwen = (instanceId?.Contains("qwen", StringComparison.OrdinalIgnoreCase) ?? false)
                  || (displayName?.Contains("qwen", StringComparison.OrdinalIgnoreCase) ?? false);
        if (!isQwen) return null;

        var enabled = root.TryGetProperty("enabled", out var e) && (e.ValueKind is JsonValueKind.True or JsonValueKind.False) ? e.GetBoolean() : true;
        string? modelName = null;
        if (root.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
        {
            foreach (var m in models.EnumerateArray())
                if (m.TryGetProperty("isDefault", out var d) && (d.ValueKind is JsonValueKind.True or JsonValueKind.False) && d.GetBoolean())
                {
                    modelName = Text(m, "name") ?? Text(m, "slug");
                    break;
                }
            if (modelName is null)
                foreach (var m in models.EnumerateArray())
                    if ((modelName = Text(m, "name") ?? Text(m, "slug")) is not null) break;
        }
        return new QwenMeta(displayName ?? instanceId ?? "Qwen", modelName, enabled);
    }

    /// <summary>The best cached Qwen entry: prefer an enabled one, else the first seen.</summary>
    private QwenMeta? CurrentQwenMeta()
    {
        QwenMeta? first = null;
        foreach (var meta in _lastQwenMeta.Values)
        {
            if (first is null) first = meta;
            if (meta.Enabled) return meta;
        }
        return first;
    }

    private sealed record Row(string Id, string Title, string Project, JsonElement Payload,
        string? RunStatus, DateTimeOffset? RunStarted, DateTimeOffset? RunCompleted, bool HasBackgroundTasks);

    public IReadOnlyList<Agent> ReadAgents(DateTimeOffset now) => ReadDatabase(now).Agents;

    /// <summary>Opens T3 Code's database once and returns both the agent list and the local Qwen status.</summary>
    private (IReadOnlyList<Agent> Agents, LocalModelStatus? LocalQwen) ReadDatabase(DateTimeOffset now)
    {
        var tokens = ReadQwenTokens(now);
        var path = Path.Combine(home, "userdata", "statev2.sqlite");
        if (!File.Exists(path))
            return ([], BuildLocalQwen(0, 0, 0, 0, 0, 0, null, null, null, tokens));

        // Pooling off: hold no handle on T3 Code's database between reads.
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 2 }.ToString());
        db.Open();

        var agents = ReadAgentsFromDb(db, now);
        var localQwen = ReadLocalQwen(db, now, tokens);
        return (agents, localQwen);
    }

    private IReadOnlyList<Agent> ReadAgentsFromDb(SqliteConnection db, DateTimeOffset now)
    {
        var rows = new Dictionary<string, Row>();
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = """
                SELECT t.thread_id, t.title, COALESCE(p.title, ''), t.payload_json,
                       r.status, r.requested_at, r.completed_at,
                       json_array_length(COALESCE(json_extract(pt.payload_json, '$.pendingBackgroundTasks'), '[]'))
                FROM orchestration_v2_projection_threads t
                LEFT JOIN projection_projects p ON p.project_id = t.project_id
                LEFT JOIN orchestration_v2_projection_provider_threads pt ON pt.provider_thread_id = t.active_provider_thread_id
                LEFT JOIN orchestration_v2_projection_runs r ON r.run_id = (
                    SELECT run_id FROM orchestration_v2_projection_runs
                    WHERE thread_id = t.thread_id AND status <> 'rolled_back'
                    ORDER BY ordinal DESC LIMIT 1)
                WHERE t.deleted_at IS NULL AND t.archived_at IS NULL
                """;
            using var read = cmd.ExecuteReader();
            while (read.Read())
            {
                using var payload = JsonDocument.Parse(read.GetString(3));
                rows[read.GetString(0)] = new Row(read.GetString(0), read.GetString(1), read.GetString(2),
                    payload.RootElement.Clone(), read.IsDBNull(4) ? null : read.GetString(4),
                    ParseDate(read.IsDBNull(5) ? null : read.GetString(5)),
                    ParseDate(read.IsDBNull(6) ? null : read.GetString(6)),
                    !read.IsDBNull(7) && read.GetInt64(7) > 0);
            }
        }

        // A subagent's question belongs to the thread the user can see.
        var waiting = new Dictionary<string, DateTimeOffset>();
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "SELECT thread_id, created_at FROM orchestration_v2_projection_runtime_requests WHERE status = 'pending'";
            using var read = cmd.ExecuteReader();
            while (read.Read())
            {
                var owner = VisibleOwner(read.GetString(0), rows);
                var asked = ParseDate(read.GetString(1)) ?? now;
                if (!waiting.TryGetValue(owner, out var earlier) || asked < earlier) waiting[owner] = asked;
            }
        }

        var agents = new List<Agent>();
        foreach (var row in rows.Values)
        {
            if (IsSubagent(row.Payload)) continue;
            if (Text(row.Payload, "settledAt") is not null || Text(row.Payload, "settledOverride") == "settled") continue;
            var asked = waiting.TryGetValue(row.Id, out var at) ? at : (DateTimeOffset?)null;
            if (asked is null && Date(row.Payload, "snoozedUntil") > now) continue;
            if (Classify(row.RunStatus, asked is not null, row.HasBackgroundTasks) is not { } state) continue;

            var since = asked ?? (state == AgentState.Working ? row.RunStarted : row.RunCompleted) ?? row.RunStarted ?? now;
            var unseen = row.RunCompleted > Date(row.Payload, "lastVisitedAt");
            agents.Add(new Agent(row.Id, row.Title, row.Project, state, since, unseen));
        }
        return agents.OrderBy(a => Rank(a)).ThenByDescending(a => a.Since).ToList();
    }

    // Matches a run to Qwen via its provider instance or the selected model, case-insensitively.
    private const string QwenRunMatch =
        "lower(COALESCE(r.provider_instance_id, json_extract(r.payload_json, '$.providerInstanceId'), '')) LIKE '%qwen%' " +
        "OR lower(COALESCE(json_extract(r.payload_json, '$.modelSelection.model'), '')) LIKE '%qwen%'";
    private const string QwenThreadMatch =
        "lower(COALESCE(pt.provider_instance_id, json_extract(pt.payload_json, '$.providerInstanceId'), '')) LIKE '%qwen%'";
    private const string ActiveRunStatuses = "'running','waiting','preparing','starting','queued'";

    private LocalModelStatus? ReadLocalQwen(SqliteConnection db, DateTimeOffset now, LocalTokenBurn? tokens)
    {
        var today = now.ToLocalTime().Date;
        var totalRuns = 0; var activeRuns = 0; var runsToday = 0; var failedToday = 0;
        DateTimeOffset? lastRunAt = null;

        try
        {
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = $"""
                    SELECT r.status, r.requested_at, r.completed_at, t.deleted_at
                    FROM orchestration_v2_projection_runs r
                    LEFT JOIN orchestration_v2_projection_threads t ON t.thread_id = r.thread_id
                    WHERE r.status <> 'rolled_back' AND ({QwenRunMatch})
                    """;
                using var read = cmd.ExecuteReader();
                while (read.Read())
                {
                    totalRuns++;
                    var status = read.IsDBNull(0) ? null : read.GetString(0);
                    var deleted = !read.IsDBNull(3);
                    if (status is "running" or "waiting" or "preparing" or "starting" or "queued" && !deleted) activeRuns++;

                    var requested = ParseDate(read.IsDBNull(1) ? null : read.GetString(1));
                    var completed = ParseDate(read.IsDBNull(2) ? null : read.GetString(2));
                    if (requested is { } req && req.ToLocalTime().Date == today) runsToday++;
                    if (status == "failed" && requested is { } failed && failed.ToLocalTime().Date == today) failedToday++;

                    if ((completed ?? requested) is { } last && (lastRunAt is null || last > lastRunAt)) lastRunAt = last;
                }
            }
        }
        catch (SqliteException) { }

        var backgroundTasks = CountScalar(db, $"""
            SELECT COUNT(DISTINCT pt.provider_thread_id)
            FROM orchestration_v2_projection_provider_threads pt
            JOIN orchestration_v2_projection_threads t ON t.thread_id = pt.thread_id
            WHERE t.deleted_at IS NULL AND ({QwenThreadMatch})
              AND json_array_length(COALESCE(json_extract(pt.payload_json, '$.pendingBackgroundTasks'), '[]')) > 0
              AND NOT EXISTS (SELECT 1 FROM orchestration_v2_projection_runs r
                              WHERE r.thread_id = pt.thread_id AND r.status IN ({ActiveRunStatuses}))
            """);

        var needsYou = CountScalar(db, $"""
            SELECT COUNT(DISTINCT rr.thread_id)
            FROM orchestration_v2_projection_runtime_requests rr
            JOIN orchestration_v2_projection_threads t ON t.thread_id = rr.thread_id
            LEFT JOIN orchestration_v2_projection_runs r ON r.run_id = (
                SELECT run_id FROM orchestration_v2_projection_runs
                WHERE thread_id = t.thread_id AND status <> 'rolled_back'
                ORDER BY ordinal DESC LIMIT 1)
            WHERE rr.status = 'pending' AND t.deleted_at IS NULL
              AND r.run_id IS NOT NULL AND ({QwenRunMatch})
            """);

        var (contextUsed, contextMax) = ReadQwenContext(db);
        return BuildLocalQwen(activeRuns, backgroundTasks, needsYou, totalRuns, runsToday, failedToday, contextUsed, contextMax, lastRunAt, tokens);
    }

    private static int CountScalar(SqliteConnection db, string sql)
    {
        try
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = sql;
            var result = cmd.ExecuteScalar();
            return result is null or DBNull ? 0 : Convert.ToInt32(result);
        }
        catch (SqliteException) { return 0; }
    }

    /// <summary>Context usage from the newest active Qwen provider thread, falling back to the newest one with both values set.</summary>
    private static (long? Used, long? Max) ReadQwenContext(SqliteConnection db)
    {
        const string select = "SELECT json_extract(pt.payload_json, '$.contextUsage.usedTokens'), json_extract(pt.payload_json, '$.contextUsage.maxTokens')";
        var from = "FROM orchestration_v2_projection_provider_threads pt";

        var active = QueryContext(db, $"{select} {from} WHERE ({QwenThreadMatch}) AND pt.status = 'active' ORDER BY pt.updated_at DESC LIMIT 1");
        if (active is { } a && (a.Used is > 0 || a.Max is > 0)) return a;

        return QueryContext(db, $"{select} {from} WHERE ({QwenThreadMatch}) " +
            "AND json_extract(pt.payload_json, '$.contextUsage.usedTokens') > 0 " +
            "AND json_extract(pt.payload_json, '$.contextUsage.maxTokens') > 0 " +
            "ORDER BY pt.updated_at DESC LIMIT 1") ?? (null, null);
    }

    private static (long? Used, long? Max)? QueryContext(SqliteConnection db, string sql)
    {
        try
        {
            using var cmd = db.CreateCommand();
            cmd.CommandText = sql;
            using var read = cmd.ExecuteReader();
            if (read.Read())
                return (read.IsDBNull(0) ? null : read.GetInt64(0), read.IsDBNull(1) ? null : read.GetInt64(1));
        }
        catch (SqliteException) { }
        return null;
    }

    /// <summary>Tokens local Qwen Code burned, summed from its read-only usage JSONL logs. Null when there are none.</summary>
    public LocalTokenBurn? ReadQwenTokens(DateTimeOffset now)
    {
        string[] files;
        try
        {
            var dir = Path.Combine(_qwenHome, "usage");
            if (!Directory.Exists(dir)) return null;
            files = Directory.GetFiles(dir, "token-usage-*.jsonl");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }

        var live = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
        foreach (var gone in _tokenFiles.Keys.Where(f => !live.Contains(f)).ToList())
            _tokenFiles.Remove(gone);

        var todayKey = now.ToLocalTime().ToString("yyyy-MM-dd");
        var today = new TokenSums();
        var allTime = new TokenSums();
        foreach (var file in files)
        {
            if (LoadTokenFile(file) is not { } days) continue;
            foreach (var (day, sums) in days)
            {
                allTime.Total += sums.Total; allTime.Input += sums.Input; allTime.Output += sums.Output;
                allTime.Cached += sums.Cached; allTime.Thoughts += sums.Thoughts;
                allTime.DurationMs += sums.DurationMs; allTime.Requests += sums.Requests;
                if (day == todayKey)
                {
                    today.Total += sums.Total; today.Input += sums.Input; today.Output += sums.Output;
                    today.Cached += sums.Cached; today.Thoughts += sums.Thoughts;
                    today.DurationMs += sums.DurationMs; today.Requests += sums.Requests;
                }
            }
        }

        if (allTime.Requests == 0 && allTime.Total == 0) return null;
        return new LocalTokenBurn(today.Total, today.Input, today.Output, today.Cached, today.Thoughts, today.Requests,
            allTime.Total, allTime.Input, allTime.Output, allTime.Cached, allTime.Thoughts, allTime.Requests,
            today.DurationMs, allTime.DurationMs);
    }

    /// <summary>Parses one token-usage JSONL into per-day sums, re-reading only when the file's timestamp or size changed.</summary>
    private Dictionary<string, TokenSums>? LoadTokenFile(string file)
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
            return _tokenFiles.TryGetValue(file, out var kept) ? kept.Days : null;
        }

        if (_tokenFiles.TryGetValue(file, out var entry) && entry.WrittenUtc == writtenUtc && entry.Length == length)
            return entry.Days;

        var days = new Dictionary<string, TokenSums>();
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            string? line;
            while ((line = reader.ReadLine()) is not null)
            {
                if (line.Trim().Length == 0) continue;
                JsonElement obj;
                try
                {
                    using var doc = JsonDocument.Parse(line);
                    obj = doc.RootElement.Clone();
                }
                catch (JsonException) { continue; } // A half-written line being appended never breaks the read.
                if (obj.ValueKind != JsonValueKind.Object) continue;

                var input = Num(obj, "inputTokens");
                var output = Num(obj, "outputTokens");
                var total = obj.TryGetProperty("totalTokens", out var t) && t.ValueKind == JsonValueKind.Number && t.TryGetInt64(out var given) ? given : input + output;
                var day = Text(obj, "localDate") ?? ParseDate(Text(obj, "timestamp"))?.ToLocalTime().ToString("yyyy-MM-dd");
                if (day is null) continue;
                if (!days.TryGetValue(day, out var sums)) days[day] = sums = new TokenSums();
                sums.Total += total;
                sums.Input += input;
                sums.Output += output;
                sums.Cached += Num(obj, "cachedTokens");
                sums.Thoughts += Num(obj, "thoughtsTokens");
                sums.DurationMs += Num(obj, "apiDurationMs");
                sums.Requests++;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Locked or being rewritten: keep the last good buckets for this file.
            return _tokenFiles.TryGetValue(file, out var kept) ? kept.Days : null;
        }

        _tokenFiles[file] = new TokenFile(writtenUtc, length, days);
        return days;
    }

    internal static long Num(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out var n) ? n : 0;

    /// <summary>Builds the local Qwen status, or null when Qwen is absent and has never run, so users without it see no change.</summary>
    private LocalModelStatus? BuildLocalQwen(int activeRuns, int backgroundTasks, int needsYou,
        int totalRuns, int runsToday, int failedToday, long? contextUsed, long? contextMax, DateTimeOffset? lastRunAt,
        LocalTokenBurn? tokens)
    {
        var meta = CurrentQwenMeta();
        var configured = meta is { Enabled: true };
        if (!configured && totalRuns == 0 && activeRuns == 0 && backgroundTasks == 0 && needsYou == 0 && tokens is null) return null;

        return new LocalModelStatus(
            meta?.Name ?? "Qwen", meta?.ModelName, configured, IsStrataRunning(),
            activeRuns, backgroundTasks, needsYou, runsToday, totalRuns, failedToday,
            contextUsed, contextMax, lastRunAt, tokens);
    }

    private static bool IsStrataRunning()
    {
        try
        {
            var processes = Process.GetProcessesByName("strata");
            try { return processes.Length > 0; }
            finally { foreach (var p in processes) p.Dispose(); }
        }
        catch { return false; }
    }

    /// <summary>Same order of precedence as T3 Code's own sidebar labels.</summary>
    public static AgentState? Classify(string? runStatus, bool hasPendingRequest, bool hasBackgroundTasks) =>
        hasPendingRequest ? AgentState.NeedsYou
        : runStatus switch
        {
            null => null,
            "running" or "waiting" or "preparing" or "starting" or "queued" => AgentState.Working,
            "failed" => AgentState.Failed,
            _ when hasBackgroundTasks => AgentState.Background,
            "completed" => AgentState.Finished,
            _ => AgentState.Stopped,
        };

    private static int Rank(Agent a) => a.State switch
    {
        AgentState.NeedsYou => 0,
        AgentState.Failed or AgentState.Finished when a.Unseen => 1,
        AgentState.Working or AgentState.Background => 2,
        _ => 3,
    };

    private static bool IsSubagent(JsonElement payload) => Lineage(payload, "relationshipToParent") == "subagent";

    private static string VisibleOwner(string id, Dictionary<string, Row> rows)
    {
        for (var hops = 0; hops < 20 && rows.TryGetValue(id, out var row) && IsSubagent(row.Payload); hops++)
        {
            if (Lineage(row.Payload, "parentThreadId") is not { } parent) break;
            id = parent;
        }
        return id;
    }

    private bool IsRunning()
    {
        try
        {
            using var doc = JsonDocument.Parse(ReadShared(Path.Combine(home, "userdata", "server-runtime.json")));
            using var process = Process.GetProcessById(doc.RootElement.GetProperty("pid").GetInt32());
            return !process.HasExited;
        }
        catch { return false; }
    }

    internal static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string? Lineage(JsonElement payload, string key) =>
        payload.TryGetProperty("lineage", out var l) && l.ValueKind == JsonValueKind.Object ? Text(l, key) : null;
    internal static string? Text(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static DateTimeOffset? Date(JsonElement e, string key) => ParseDate(Text(e, key));
    internal static DateTimeOffset? ParseDate(string? s) =>
        DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeUniversal, out var d) ? d : null;
}

public static class Format
{
    public static string Span(TimeSpan t) =>
        t.TotalMinutes < 1 ? "under 1m"
        : t.TotalHours < 1 ? $"{(int)t.TotalMinutes}m"
        : t.TotalDays < 1 ? $"{(int)t.TotalHours}h {t.Minutes}m"
        : $"{(int)t.TotalDays}d {t.Hours}h";

    public static string Reset(DateTimeOffset? at, DateTimeOffset now)
    {
        if (at is not { } reset) return "No reset time";
        if (reset <= now) return "Reset";
        var local = reset.ToLocalTime();
        return reset - now < TimeSpan.FromHours(24)
            ? $"Resets in {Span(reset - now)}, {local:h:mm tt}"
            : $"Resets {local:ddd MMM d, h:mm tt}";
    }

    public static string Clock(DateTimeOffset at, DateTimeOffset now) =>
        at.ToLocalTime().Date == now.ToLocalTime().Date ? $"{at.ToLocalTime():h:mm tt}" : $"{at.ToLocalTime():ddd h tt}";

    /// <summary>One provider in a few words, such as "80% session, 82% weekly".</summary>
    public static string Usage(ProviderUsage p, DateTimeOffset now)
    {
        var live = p.Limits.Select(l => l.ResetsAt <= now ? l with { UsedPercent = 0 } : l).ToList();
        var spent = live.Where(l => l.UsedPercent >= 100).ToList();
        if (spent.Count > 0)
            return spent.Max(l => l.ResetsAt) is { } until ? $"out until {Clock(until, now)}" : "limit reached";
        return string.Join(", ", live.Select(l => $"{l.UsedPercent:0}% {l.Label.ToLowerInvariant()}"));
    }

    public static string Status(Agent a, DateTimeOffset now)
    {
        var span = Span(now - a.Since);
        return a.State switch
        {
            AgentState.NeedsYou => $"Needs you, {span}",
            AgentState.Working => $"Working, {span}",
            AgentState.Background => "Background task running",
            AgentState.Failed => $"Failed {span} ago",
            AgentState.Finished => $"Finished {span} ago",
            _ => $"Stopped {span} ago",
        };
    }

    /// <summary>A token count in plain words, such as "950", "12.8k", "3.45M", "250M" or "1.25B".</summary>
    public static string Tokens(long count)
    {
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        return count switch
        {
            < 1_000 => count.ToString(ci),
            < 1_000_000 => (count / 1000.0).ToString("0.#", ci) + "k",
            < 10_000_000 => (count / 1_000_000.0).ToString("0.##", ci) + "M",
            < 1_000_000_000 => (count / 1_000_000.0).ToString("0.#", ci) + "M",
            _ => (count / 1_000_000_000.0).ToString("0.##", ci) + "B",
        };
    }

    /// <summary>Local Qwen's current state in a few words.</summary>
    public static string LocalStatus(LocalModelStatus q) =>
        q.NeedsYou > 0 ? (q.NeedsYou == 1 ? "1 needs you" : $"{q.NeedsYou} need you")
        : q.ActiveRuns > 0 ? $"{q.ActiveRuns} running"
        : q.BackgroundTasks > 0 ? $"{q.BackgroundTasks} background"
        : q.ServerRunning ? "Ready"
        : "Idle";

    /// <summary>How much local Qwen has run, such as "8 today, 42 total, 1 failed".</summary>
    public static string LocalRuns(LocalModelStatus q)
    {
        var runs = $"{q.RunsToday} today, {q.TotalRuns} total";
        return q.FailedToday > 0 ? $"{runs}, {q.FailedToday} failed" : runs;
    }

    /// <summary>A compact one-liner for the tray tooltip, such as "1 running, 8 today" or "ready, 12 today, 15.8M tok".</summary>
    public static string LocalSummary(LocalModelStatus q, DateTimeOffset now)
    {
        if (q.TotalRuns == 0 && !q.InUse && q.Tokens is null) return "no runs yet";
        var burn = q.Tokens is { TodayTotal: > 0 } t ? $", {Format.Tokens(t.TodayTotal)} tok" : "";
        return q.TotalRuns == 0 && !q.InUse
            ? $"{LocalStatus(q).ToLowerInvariant()}{burn}"
            : $"{LocalStatus(q).ToLowerInvariant()}, {q.RunsToday} today{burn}";
    }
}
