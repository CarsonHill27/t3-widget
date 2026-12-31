using System.IO;

namespace T3Widget.Tests;

public sealed class TokenTests : IDisposable
{
    private readonly FakeHome _home = new();
    public void Dispose() => _home.Dispose();

    private static string QwenLine(string session, string day, int input, int cached, int output, int thinking) =>
        $$"""{"sessionId":"{{session}}","localDate":"{{day}}","inputTokens":{{input}},"cachedTokens":{{cached}},"outputTokens":{{output}},"thoughtsTokens":{{thinking}},"apiDurationMs":500}""";

    [Fact]
    public void Parts_never_overlap()
    {
        var bucket = TokenBucket.From(input: 100, cacheRead: 60, cacheWrite: 10, output: 40, thinking: 15);
        Assert.Equal((30L, 60L, 10L, 25L, 15L, 140L),
            (bucket.Input, bucket.CacheRead, bucket.CacheWrite, bucket.Output, bucket.Thinking, bucket.Total));
    }

    [Fact]
    public void Archived_threads_count_and_deleted_ones_dont()
    {
        _home.Thread("open");
        _home.Thread("archived", archived: true);
        _home.Thread("deleted", deleted: true);
        foreach (var id in new[] { "open", "archived", "deleted" }) _home.Turn(id, 0, 100, 0, 0, 10, 0);
        var report = _home.Tokens().Read(FakeHome.Now);
        Assert.Null(report.Error);
        Assert.Equal(220, report.ProviderTotals["codex"].Total);
        Assert.Equal(220, report.Days["2026-06-15"].Total);
        Assert.Equal(2, report.Threads.Count);
    }

    [Fact]
    public void The_trend_covers_14_days_and_totals_cover_everything()
    {
        _home.Thread("a");
        foreach (var daysAgo in new[] { 0, 13, 14 }) _home.Turn("a", daysAgo, 100, 0, 0, 0, 0);
        var report = _home.Tokens().Read(FakeHome.Now);
        Assert.Equal(["2026-06-02", "2026-06-15"], report.Days.Keys.Order());
        Assert.Equal((100L, 300L), (report.Threads[0].Today.Total, report.Threads[0].AllTime.Total));
    }

    [Fact]
    public void Qwen_sessions_go_to_their_thread_and_the_rest_only_to_the_total()
    {
        _home.Thread("q", provider: "acpRegistry_qwen_code");
        _home.QwenLog(QwenLine("native-q", "2026-06-15", 100, 40, 20, 5), QwenLine("elsewhere", "2026-06-14", 50, 0, 10, 0), "{\"sessionId\":\"nat");
        var report = _home.Tokens().Read(FakeHome.Now);
        Assert.Equal(180, report.ProviderTotals["Qwen"].Total);
        Assert.Equal(120, Assert.Single(report.Threads).AllTime.Total);

        // The widget's own Qwen section has to agree with the pop-out.
        var burn = _home.Data().ReadQwenTokens(FakeHome.Now)!;
        Assert.Equal((120L, 180L), (burn.Today.Total, burn.AllTime.Total));
    }

    [Fact]
    public void Progress_counts_sources_not_turns()
    {
        _home.Thread("a");
        for (var i = 0; i < 5; i++) _home.Turn("a", 0, 100, 0, 0, 0, 0);
        _home.QwenLog(QwenLine("x", "2026-06-15", 1, 0, 1, 0));
        var progress = new List<(int, int)>();
        _home.Tokens().Read(FakeHome.Now, r => progress.Add((r.Scanned, r.Sources)));
        Assert.Equal([(1, 2), (2, 2)], progress);
    }

    [Fact]
    public void An_unreadable_database_is_reported()
    {
        File.WriteAllText(_home.DbPath, "not a database, but long enough to be looked at properly");
        Assert.NotNull(_home.Tokens().Read(FakeHome.Now).Error);
    }
}
