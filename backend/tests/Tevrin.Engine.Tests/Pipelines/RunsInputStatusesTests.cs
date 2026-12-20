using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;

namespace Tevrin.Engine.Tests.Pipelines;

/// <summary>
/// FR-619 (1.1.0 M129, §4.130): the extended <c>from_runs</c>. <c>statuses: [completed, vetoed]</c> lists both kinds of
/// run, each item with its run id and start time; a run is placed by its start until it ends; <c>anchor: run_start</c>
/// measures the window from the current run's start; the legacy <c>status</c> keeps a vetoed run as completed; and the
/// rule inputs JSON reads them.
/// </summary>
public sealed class RunsInputStatusesTests
{
    private static readonly DateTimeOffset Now = new(2030, 12, 9, 6, 0, 0, TimeSpan.Zero);
    private static readonly Guid Current = Guid.CreateVersion7();

    private static RunsInputDefinition Input(params string[] statuses) =>
        new("fixture-qa", "scores", "7d") { Statuses = statuses.Length == 0 ? null : statuses };

    private static RunsInputCandidate Candidate(TimeSpan ago, string content, GenericRunStatus status = GenericRunStatus.Completed, string? outcome = null, bool ended = true) =>
        new(Guid.CreateVersion7(), "fixture-qa", status, Now - ago - TimeSpan.FromHours(1), ended ? Now - ago : null, content) { Outcome = outcome };

    [Fact]
    public void FR619_statuses_completed_and_vetoed_lists_both_with_their_run_ids()
    {
        var completed = Candidate(TimeSpan.FromDays(1), "done");
        var vetoed = Candidate(TimeSpan.FromDays(2), "vetoed", outcome: "vetoed");
        var failed = Candidate(TimeSpan.FromDays(3), "failed", GenericRunStatus.Failed);

        var items = RunsInputRules.Select(Input("completed", "vetoed"), [completed, vetoed, failed], Current, Now);

        Assert.Equal(["done", "vetoed"], items.Select(i => i.Content));
        Assert.Equal([(completed.RunId, completed.StartedAt, "completed"), (vetoed.RunId, vetoed.StartedAt, "vetoed")],
            items.Select(i => (i.Run!.RunId, i.Run.StartedAt, i.Run.Status)));
    }

    [Fact]
    public void FR619_statuses_vetoed_alone_leaves_out_completed_runs_and_completed_alone_leaves_out_vetoed()
    {
        RunsInputCandidate[] candidates = [Candidate(TimeSpan.FromDays(1), "done"), Candidate(TimeSpan.FromDays(2), "vetoed", outcome: "vetoed")];

        Assert.Equal(["vetoed"], RunsInputRules.Select(Input("vetoed"), candidates, Current, Now).Select(i => i.Content));
        Assert.Equal(["done"], RunsInputRules.Select(Input("completed"), candidates, Current, Now).Select(i => i.Content));
    }

    [Fact]
    public void FR619_the_legacy_status_keeps_a_vetoed_run_as_completed()
    {
        RunsInputCandidate[] candidates = [Candidate(TimeSpan.FromDays(1), "done"), Candidate(TimeSpan.FromDays(2), "vetoed", outcome: "vetoed")];

        Assert.Equal(["done", "vetoed"], RunsInputRules.Select(new RunsInputDefinition("fixture-qa", "scores", "7d"), candidates, Current, Now).Select(i => i.Content));
    }

    [Fact]
    public void FR619_an_active_run_is_placed_by_its_start()
    {
        var active = Candidate(TimeSpan.FromDays(1), "running", GenericRunStatus.WaitingOnGate, ended: false);
        var old = Candidate(TimeSpan.FromDays(9), "old", GenericRunStatus.Running, ended: false);

        var items = RunsInputRules.Select(Input("active"), [active, old], Current, Now);

        Assert.Equal(["running"], items.Select(i => i.Content));
        Assert.Equal(("active", null), (items[0].Run!.Status, items[0].Run!.CompletedAt));
    }

    [Fact]
    public void FR619_anchor_run_start_measures_the_window_from_the_current_run_start()
    {
        var input = Input("completed") with { Anchor = RunsWindowAnchor.RunStart };
        var runStart = Now - TimeSpan.FromDays(3);

        Assert.Equal(runStart - TimeSpan.FromDays(7), RunsInputRules.Since(input, Now, runStart));
        Assert.Equal(Now - TimeSpan.FromDays(7), RunsInputRules.Since(input with { Anchor = RunsWindowAnchor.Now }, Now, runStart));
        var items = RunsInputRules.Select(input, [Candidate(TimeSpan.FromDays(9), "nine days ago"), Candidate(TimeSpan.FromDays(1), "after the run started")], Current, Now, runStart);
        Assert.Equal(["nine days ago"], items.Select(i => i.Content));
        Assert.Equal(runStart, RunsInputRules.Until(input, Now, runStart));
    }

    [Fact]
    public void FR619_the_status_filter_maps_names_to_run_statuses()
    {
        var (others, completed, vetoed) = RunsInputRules.StatusFilter(["vetoed", "failed", "active"]);

        Assert.False(completed);
        Assert.True(vetoed);
        Assert.Contains(GenericRunStatus.Failed, others);
        Assert.Contains(GenericRunStatus.WaitingOnGate, others);
        Assert.DoesNotContain(GenericRunStatus.Cancelled, others);
    }

    [Fact]
    public void FR619_list_items_in_rule_inputs_carry_run_id_start_and_status()
    {
        var candidate = Candidate(TimeSpan.FromDays(1), """{ "score": 1 }""", outcome: "vetoed");
        var items = RunsInputRules.Select(Input("completed", "vetoed"), [candidate], Current, Now);
        var declared = new DeclaredInputs([new DeclaredInput("past", DeclaredInputKind.FromRuns) { FromRuns = Input("completed", "vetoed") }]);

        var built = DeclaredInputValues.Build(declared, new Dictionary<string, InputData> { ["past"] = new InputData.Entries(items, ArtifactFormat.Json) });

        Assert.True(built.IsSuccess);
        var item = built.Value.GetProperty("past")[0];
        Assert.Equal(candidate.RunId, item.GetProperty("runId").GetGuid());
        Assert.Equal(DeclaredInputValues.Time(candidate.StartedAt), item.GetProperty("startedAt").GetString());
        Assert.Equal("vetoed", item.GetProperty("status").GetString());
    }

    [Fact]
    public void FR619_a_rule_reads_statuses_and_anchor_and_refuses_both_status_and_statuses()
    {
        var parsed = RuleParser.Parse("dup", Domain.Packs.UserPackRuleType.Check, """
            { "inputs": { "past": { "from_runs": { "pipeline": "job-application", "artifact": "job_posting", "window": "30d", "statuses": ["completed", "vetoed"], "anchor": "run_start" } } },
              "checks": [{ "id": "D1", "kind": "require", "that": "size(past) == 0", "message": "seen" }] }
            """);
        var both = RuleParser.Parse("dup", Domain.Packs.UserPackRuleType.Check, """
            { "inputs": { "past": { "from_runs": { "pipeline": "p", "artifact": "a", "window": "30d", "status": "completed", "statuses": ["vetoed"] } } },
              "checks": [{ "id": "D1", "kind": "require", "that": "true", "message": "x" }] }
            """);
        var unknown = RuleParser.Parse("dup", Domain.Packs.UserPackRuleType.Check, """
            { "inputs": { "past": { "from_runs": { "pipeline": "p", "artifact": "a", "window": "30d", "statuses": ["done"] } } },
              "checks": [{ "id": "D1", "kind": "require", "that": "true", "message": "x" }] }
            """);

        Assert.True(parsed.IsValid, string.Join(" | ", parsed.Diagnostics));
        var runs = Assert.Single(parsed.Rule!.Inputs!.Entries).FromRuns!;
        Assert.Equal(["completed", "vetoed"], runs.Statuses!);
        Assert.Equal(RunsWindowAnchor.RunStart, runs.Anchor);
        Assert.NotEmpty(both.Diagnostics);
        Assert.NotEmpty(unknown.Diagnostics);
    }
}
