using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Infrastructure.MarketData.Alpaca;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Markets;
using S = Tevrin.IntegrationTests.Pipelines.MarketsFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>FR-419–FR-425: the main flow: the universe veto, grounding, isolated cases, the limits and the risk veto, the
/// strict-mode gate, and the record.</summary>
public sealed partial class MarketsPackTests
{
    private static string[] Findings(StageExecution execution) => JsonSerializer.Deserialize<string[]>(execution.VetoFindings!)!;

    [Fact]
    public async Task FR422_a_restricted_symbol_ends_the_run_vetoed_with_U2_and_no_agent_runs()
    {
        var script = new Script();
        await using var app = App(script, new FakePriceHistory());
        using var fixture = await DeskAsync(app);

        var runId = await RunAsync(app, fixture, request: S.Request("GME"));

        var row = await RowAsync(app, runId);
        Assert.Equal((GenericRunStatus.Completed, "vetoed"), (row.Status, row.Outcome));
        Assert.Equal([$"{MarketsGuardNames.Universe}: U2: GME is on the desk's restricted list"], Findings(await ExecutionAsync(app, runId, "snapshot")));
        Assert.Empty(script.Prompts);
        Assert.Empty(await ProjectApi.WithDbAsync(app, db => db.AgentRuns.AsNoTracking().Where(r => r.PipelineRunId == runId).ToListAsync(Ct)));
    }

    [Fact]
    public async Task FR421_bull_and_bear_never_see_each_others_case_and_both_rebuttals_hold_both_cases()
    {
        var script = new Script();
        await using var app = App(script, new FakePriceHistory());
        using var fixture = await DeskAsync(app);

        var runId = await RunAsync(app, fixture);

        Assert.Equal(GenericRunStatus.Completed, (await RowAsync(app, runId)).Status);
        var bull = Assert.Single(script.Bull.Prompts);
        var bear = Assert.Single(script.Bear.Prompts);
        Assert.Contains("You are the Bull Analyst", bull, StringComparison.Ordinal);
        Assert.DoesNotContain(S.BearThesis, bull, StringComparison.Ordinal);
        Assert.DoesNotContain("52-week high of 100.5", bull, StringComparison.Ordinal);
        Assert.Contains("You are the Bear Analyst", bear, StringComparison.Ordinal);
        Assert.DoesNotContain(S.BullThesis, bear, StringComparison.Ordinal);
        Assert.DoesNotContain("Data-centre revenue rose 35%", bear, StringComparison.Ordinal);
        foreach (var (prompt, side) in new[] { (Assert.Single(script.BullRebuttal.Prompts), "bull"), (Assert.Single(script.BearRebuttal.Prompts), "bear") })
        {
            Assert.Contains(S.BullThesis, prompt, StringComparison.Ordinal);
            Assert.Contains(S.BearThesis, prompt, StringComparison.Ordinal);
            Assert.Contains($"You are the {side} side.", prompt, StringComparison.Ordinal);
        }

        // The risk manager sees the proposal, both cases, both rebuttals and the limits.
        var risk = Assert.Single(script.Risk.Prompts);
        Assert.All([S.BullThesis, S.BearThesis, "The 7.4% jump came on 35% revenue growth", "often fades", "\"maxSectorPct\"", "MSFT", "Results reset the trend."],
            text => Assert.Contains(text, risk, StringComparison.Ordinal));
    }

    [Fact]
    public async Task FR423_the_example_scan_is_rejected_with_C2_and_its_second_attempt_passes()
    {
        var script = new Script { Scanner = Script.Sequence(MarketsAgents.Scanner, S.ScanAttemptOne, S.Scan) };
        await using var app = App(script, new FakePriceHistory());
        using var fixture = await DeskAsync(app);

        var runId = await RunAsync(app, fixture);

        Assert.Equal(GenericRunStatus.Completed, (await RowAsync(app, runId)).Status);
        Assert.Equal(2, script.Scanner.Prompts.Count);
        Assert.DoesNotContain(S.ScanFinding, script.Scanner.Prompts[0], StringComparison.Ordinal);
        Assert.Contains(S.ScanFinding, script.Scanner.Prompts[1], StringComparison.Ordinal);
        using var stored = JsonDocument.Parse((await ArtifactsAsync(app, runId, MarketsArtifacts.Scan)).Last().Content);
        Assert.Equal("Trades 7.2% above its 50-day average", stored.RootElement.GetProperty("points")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task FR424_the_example_proposal_is_rejected_with_K1_and_K2_then_passes_at_4_percent_and_is_recorded()
    {
        var script = new Script { Manager = Script.Sequence(MarketsAgents.PortfolioManager, S.ProposalAttemptOne, S.Proposal) };
        await using var app = App(script, new FakePriceHistory());
        using var fixture = await DeskAsync(app);

        var runId = await RunAsync(app, fixture);

        Assert.Equal((GenericRunStatus.Completed, (string?)null), ((await RowAsync(app, runId)).Status, (await RowAsync(app, runId)).Outcome));
        Assert.Equal(2, script.Manager.Prompts.Count);
        Assert.All(S.ProposalFindings, f => Assert.Contains(f, script.Manager.Prompts[1], StringComparison.Ordinal));
        using var record = JsonDocument.Parse(Assert.Single(await ArtifactsAsync(app, runId, MarketsArtifacts.DecisionRecord)).Content);
        Assert.Equal(
            ("buy", "NVDA", 100.00m, "2030-12-02", 4m, runId.ToString("D")),
            (record.RootElement.GetProperty("action").GetString(), record.RootElement.GetProperty("symbol").GetString(),
                record.RootElement.GetProperty("entryClose").GetDecimal(), record.RootElement.GetProperty("entryDate").GetString(),
                record.RootElement.GetProperty("sizePct").GetDecimal(), record.RootElement.GetProperty("runId").GetString()));
    }

    [Fact]
    public async Task FR424_when_the_risk_manager_vetoes_the_run_ends_vetoed_with_its_findings_and_nothing_is_recorded()
    {
        var script = new Script { Risk = Script.Sequence(MarketsAgents.RiskManager, S.RiskVeto) };
        await using var app = App(script, new FakePriceHistory());
        using var fixture = await DeskAsync(app);

        var runId = await RunAsync(app, fixture);

        Assert.Equal((GenericRunStatus.Completed, "vetoed"), ((await RowAsync(app, runId)).Status, (await RowAsync(app, runId)).Outcome));
        Assert.Equal([$"{MarketsAgents.RiskManager}: {S.RiskVetoFinding}"], Findings(await ExecutionAsync(app, runId, "propose")));
        Assert.Single(await ArtifactsAsync(app, runId, MarketsArtifacts.Proposal));
        Assert.Empty(await ArtifactsAsync(app, runId, MarketsArtifacts.DecisionRecord));
    }

    [Fact]
    public async Task FR421_strict_mode_holds_decision_review_before_record_and_advisory_has_no_gate()
    {
        var script = new Script();
        await using var app = App(script, new FakePriceHistory());
        using var fixture = await DeskAsync(app);

        var strict = await RunAsync(app, fixture, "strict");
        var advisory = await RunAsync(app, fixture, "advisory");

        var gate = Assert.Single(await GatesAsync(app, strict));
        Assert.Equal((MarketsGates.DecisionReview, GateStatus.Pending), (gate.Type, gate.Status));
        Assert.Equal("review", (await RowAsync(app, strict)).CurrentStage);
        Assert.Empty(await ArtifactsAsync(app, strict, MarketsArtifacts.DecisionRecord));
        Assert.Empty(await GatesAsync(app, advisory));
        Assert.Single(await ArtifactsAsync(app, advisory, MarketsArtifacts.DecisionRecord));

        // §7: the gate's copy comes from the definition.
        var listed = Assert.Single(await ProjectApi.ReadAsync<List<PipelineGateDto>>(
            await fixture.Viewer.Client.GetAsync($"/api/pipeline-runs/{strict}/gates", Ct)));
        Assert.StartsWith("Paper decision: nothing is traded.", listed.Description, StringComparison.Ordinal);
    }

    /// <summary>FR-419: with no Alpaca keys (the real adapter, unconfigured), <c>snapshot</c> fails with
    /// <c>MARKET_DATA_UNAVAILABLE</c> and the configuration message, and no agent runs.</summary>
    [Fact]
    public async Task FR419_without_alpaca_keys_snapshot_fails_with_MARKET_DATA_UNAVAILABLE_and_the_configuration_message()
    {
        var script = new Script();
        await using var app = App(script, prices: null);
        using var fixture = await DeskAsync(app);

        var runId = await RunAsync(app, fixture);

        var job = await ProjectApi.WithDbAsync(app, db => db.Jobs.AsNoTracking()
            .Where(j => j.ProjectId == fixture.Project.Id && j.Status == JobStatus.Failed).SingleAsync(Ct));
        Assert.StartsWith(MarketDataErrorCodes.Unavailable, job.LastError, StringComparison.Ordinal);
        Assert.Contains(AlpacaPriceHistorySource.NotConfigured, job.LastError, StringComparison.Ordinal);
        Assert.Empty(await ArtifactsAsync(app, runId, MarketsArtifacts.PriceSnapshot));
        Assert.Empty(script.Prompts);
    }
}
