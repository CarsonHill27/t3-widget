using System.IO;
using Microsoft.Data.Sqlite;

namespace T3Widget.Tests;

/// <summary>A temporary T3 Code folder with made-up data, holding only the tables and columns the widget reads.</summary>
public sealed class FakeHome : IDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 6, 15, 12, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 6, 15, 12, 0, 0)));

    public string Root { get; } = Directory.CreateTempSubdirectory("t3widget-test").FullName;
    public string DbPath => Path.Combine(Root, "userdata", "statev2.sqlite");
    public string QwenHome => Path.Combine(Root, ".qwen");

    public FakeHome()
    {
        foreach (var dir in new[] { "caches", "userdata", @".qwen\usage" }) Directory.CreateDirectory(Path.Combine(Root, dir));
        Sql("""
            CREATE TABLE projection_projects (project_id TEXT, title TEXT);
            CREATE TABLE orchestration_v2_projection_threads (thread_id TEXT, project_id TEXT NOT NULL DEFAULT 'p', title TEXT NOT NULL,
                active_provider_thread_id TEXT, payload_json TEXT NOT NULL, deleted_at TEXT, archived_at TEXT);
            CREATE TABLE orchestration_v2_projection_runs (run_id TEXT, thread_id TEXT, ordinal INTEGER, status TEXT,
                provider_instance_id TEXT, requested_at TEXT, completed_at TEXT, payload_json TEXT);
            CREATE TABLE orchestration_v2_projection_runtime_requests (thread_id TEXT, status TEXT, created_at TEXT);
            CREATE TABLE orchestration_v2_projection_provider_threads (provider_thread_id TEXT, thread_id TEXT, provider TEXT,
                provider_instance_id TEXT, status TEXT, updated_at TEXT, payload_json TEXT);
            CREATE TABLE orchestration_v2_projection_provider_turns (provider_thread_id TEXT, thread_id TEXT, started_at TEXT, payload_json TEXT);
            """);
    }

    public T3Data Data() => new(Root, QwenHome);
    public TokenData Tokens() => new(Root, QwenHome);

    public void Sql(string sql)
    {
        using var db = new SqliteConnection($"Data Source={DbPath};Pooling=False");
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    /// <summary>Adds a thread with one run. <paramref name="payload"/> is the inside of its JSON object.</summary>
    public void Thread(string id, string? run = "completed", string provider = "codex", string payload = "",
        bool archived = false, bool deleted = false, bool pending = false, bool background = false)
    {
        var at = Now.AddHours(-1).UtcDateTime.ToString("o");
        var tasks = background ? "[{}]" : "[]";
        Sql($$"""
            INSERT INTO orchestration_v2_projection_threads VALUES ('{{id}}', 'p', 'Title {{id}}', 'pt-{{id}}', '{ {{payload}} }',
                {{(deleted ? $"'{at}'" : "NULL")}}, {{(archived ? $"'{at}'" : "NULL")}});
            INSERT INTO orchestration_v2_projection_provider_threads VALUES ('pt-{{id}}', '{{id}}', '{{provider}}', '{{provider}}', 'idle', '{{at}}',
                '{"pendingBackgroundTasks": {{tasks}}, "nativeThreadRef": {"nativeId": "native-{{id}}"} }');
            """);
        if (run is not null) Sql($$"""INSERT INTO orchestration_v2_projection_runs VALUES ('r-{{id}}', '{{id}}', 1, '{{run}}', '{{provider}}', '{{at}}', '{{at}}', '{}')""");
        if (pending) Sql($"INSERT INTO orchestration_v2_projection_runtime_requests VALUES ('{id}', 'pending', '{at}')");
    }

    public void Turn(string thread, int daysAgo, long input, long cached, long written, long output, long reasoning) => Sql($$"""
        INSERT INTO orchestration_v2_projection_provider_turns VALUES ('pt-{{thread}}', '{{thread}}', '{{Now.AddDays(-daysAgo).UtcDateTime:o}}',
            '{"turnTokenUsage": {"inputTokens": {{input}}, "cachedInputTokens": {{cached}}, "cacheCreationTokens": {{written}}, "outputTokens": {{output}}, "reasoningTokens": {{reasoning}} } }')
        """);

    public void QwenLog(params string[] lines) => File.WriteAllLines(Path.Combine(QwenHome, "usage", "token-usage-2026-06.jsonl"), lines);

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
