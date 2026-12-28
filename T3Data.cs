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
public record ProviderUsage(string Name, DateTimeOffset? CheckedAt, IReadOnlyList<Limit> Limits);
public record Agent(string Id, string Title, string Project, AgentState State, DateTimeOffset Since, bool Unseen);
public record Snapshot(IReadOnlyList<ProviderUsage> Usage, IReadOnlyList<Agent> Agents, bool T3Running);

/// <summary>Reads T3 Code's local files. Never writes to them and never opens a network connection.</summary>
public sealed class T3Data(string home)
{
    public static string DefaultHome =>
        Environment.GetEnvironmentVariable("T3CODE_HOME") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".t3");

    // Last good read per provider, for when T3 Code is halfway through rewriting a file.
    private readonly Dictionary<string, ProviderUsage> _lastUsage = [];
    private readonly Dictionary<string, DateTime> _readAt = [];

    public Snapshot Read() => new(ReadUsage(), ReadAgents(DateTimeOffset.UtcNow), IsRunning());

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
                if (ParseUsage(doc.RootElement) is { } usage) _lastUsage[file] = usage;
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

    private sealed record Row(string Id, string Title, string Project, JsonElement Payload,
        string? RunStatus, DateTimeOffset? RunStarted, DateTimeOffset? RunCompleted, bool HasBackgroundTasks);

    public IReadOnlyList<Agent> ReadAgents(DateTimeOffset now)
    {
        var path = Path.Combine(home, "userdata", "statev2.sqlite");
        if (!File.Exists(path)) return [];
        // Pooling off: hold no handle on T3 Code's database between reads.
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 2 }.ToString());
        db.Open();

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

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string? Lineage(JsonElement payload, string key) =>
        payload.TryGetProperty("lineage", out var l) && l.ValueKind == JsonValueKind.Object ? Text(l, key) : null;
    private static string? Text(JsonElement e, string key) =>
        e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static DateTimeOffset? Date(JsonElement e, string key) => ParseDate(Text(e, key));
    private static DateTimeOffset? ParseDate(string? s) =>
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
}
