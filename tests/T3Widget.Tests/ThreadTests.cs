namespace T3Widget.Tests;

public sealed class ThreadTests : IDisposable
{
    private readonly FakeHome _home = new();
    public void Dispose() => _home.Dispose();

    [Theory]
    [InlineData(null, false, false, null)]
    [InlineData("running", false, false, AgentState.Working)]
    [InlineData("queued", false, true, AgentState.Working)]
    [InlineData("running", true, false, AgentState.NeedsYou)]
    [InlineData("failed", false, true, AgentState.Failed)]
    [InlineData("completed", false, true, AgentState.Background)]
    [InlineData("completed", false, false, AgentState.Finished)]
    [InlineData("interrupted", false, false, AgentState.Stopped)]
    public void Status_follows_T3_Codes_order(string? run, bool pending, bool background, AgentState? expected) =>
        Assert.Equal(expected, T3Data.Classify(run, pending, background));

    [Fact]
    public void Hidden_threads_stay_hidden()
    {
        _home.Thread("shown");
        _home.Thread("archived", archived: true);
        _home.Thread("deleted", deleted: true);
        _home.Thread("never-run", run: null);
        _home.Thread("settled", payload: "\"settledAt\": \"2026-06-01T00:00:00Z\"");
        _home.Thread("snoozed", payload: "\"snoozedUntil\": \"2999-01-01T00:00:00Z\"");
        _home.Thread("snoozed-asking", payload: "\"snoozedUntil\": \"2999-01-01T00:00:00Z\"", pending: true);
        Assert.Equal(["snoozed-asking", "shown"], _home.Data().Read().Agents.Select(a => a.Id));
    }

    [Fact]
    public void A_subagents_question_counts_for_its_parent()
    {
        _home.Thread("parent", run: "running");
        _home.Thread("child", pending: true, payload: "\"lineage\": {\"relationshipToParent\": \"subagent\", \"parentThreadId\": \"parent\"}");
        var agent = Assert.Single(_home.Data().Read().Agents);
        Assert.Equal(("parent", AgentState.NeedsYou), (agent.Id, agent.State));
    }

    [Fact]
    public void Qwen_only_needs_you_for_threads_you_can_see()
    {
        _home.Thread("open", provider: "acpRegistry_qwen_code", pending: true);
        _home.Thread("archived", provider: "acpRegistry_qwen_code", pending: true, archived: true);
        _home.Thread("settled", provider: "acpRegistry_qwen_code", pending: true, payload: "\"settledOverride\": \"settled\"");
        var qwen = _home.Data().Read().LocalQwen!;
        Assert.Equal((1, 3), (qwen.NeedsYou, qwen.TotalRuns));
    }
}
