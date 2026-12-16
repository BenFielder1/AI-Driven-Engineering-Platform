using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Studio;
using S = Tevrin.IntegrationTests.Pipelines.StudioFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>FR-399–FR-404: the §3.6 acceptance bullets up to the variant pick.</summary>
public sealed partial class StudioPackTests
{
    [Fact]
    public async Task FR399_FR352_without_a_locked_channel_profile_a_run_is_409_SOURCE_ARTIFACT_MISSING_naming_Channel_profile()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, StudioPack.PackId);

        var problem = await Problems.AssertAsync(await PostStartAsync(fixture, S.Brief()), HttpStatusCode.Conflict, ErrorCodes.SourceArtifactMissing);

        Assert.Equal("Channel profile", problem.GetProperty("reason").GetString());
        Assert.Equal([StudioArtifacts.ChannelProfile], problem.GetProperty("details").EnumerateArray().Select(d => d.GetString()));
        Assert.Empty(script.Prompts);
    }

    [Fact]
    public async Task FR401_the_4_89_research_attempt_1_is_rejected_with_R2_and_R3_and_attempt_2_passes()
    {
        var script = new Script { Researcher = Script.Sequence(StudioAgents.Researcher, S.NotesAttemptOne, S.Notes) };
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, StudioPack.PackId);
        await SeedProfileAsync(fixture);

        var runId = await RunAsync(app, fixture);

        var attempts = await RunsOfAsync(app, runId, StudioAgents.Researcher);
        Assert.Equal(2, attempts.Count);
        Assert.Contains("R2: f2's quote isn't in source s1", attempts[0].Error, StringComparison.Ordinal);
        Assert.Contains("R3: f1 states \"2.1\", which isn't in its quote", attempts[0].Error, StringComparison.Ordinal);
        Assert.Null(attempts[1].Error);
        Assert.Contains("R2: f2's quote isn't in source s1", script.Researcher.Prompts[1], StringComparison.Ordinal);
        Assert.Contains("CPI inflation fell to 2.3% in April 2024", Assert.Single(await ArtifactsAsync(app, runId, StudioArtifacts.ResearchNotes)).Content, StringComparison.Ordinal);
        Assert.Single(script.Writer.Prompts);
    }

    [Fact]
    public async Task FR402_FR377_the_4_90_write_attempt_1_is_rejected_by_S1_and_S3_attempt_2_by_the_fact_checker_and_3_passes()
    {
        var script = new Script
        {
            Writer = Script.Sequence(StudioAgents.ScriptWriter, S.ScriptAttemptOne, S.ScriptAttemptTwo, S.ScriptFinal),
            Checker = Script.Sequence(StudioAgents.ScriptFactChecker, S.ProvesRejected, S.PassWithWarning),
        };
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, StudioPack.PackId);
        await SeedProfileAsync(fixture);

        var runId = await RunAsync(app, fixture);

        var attempts = await RunsOfAsync(app, runId, StudioAgents.ScriptWriter);
        Assert.Equal(3, attempts.Count);

        // Attempt 1: S1 and S3, and no fact-checker run (FR-377: the guard rejected it first).
        Assert.Contains("S1: sections[0].lines[2]", attempts[0].Error, StringComparison.Ordinal);
        Assert.Contains("S3: sections[0].lines[1] states \"2.1\", which isn't in its facts (f1)", attempts[0].Error, StringComparison.Ordinal);
        Assert.Null(attempts[0].ValidatorFindings);

        // Attempt 2: the guard passed and the fact-checker rejected "proves".
        Assert.Contains("'proves' claims a cause; f1 reports a figure", attempts[1].Error, StringComparison.Ordinal);
        Assert.Null(attempts[2].Error);
        Assert.Equal(2, (await RunsOfAsync(app, runId, StudioAgents.ScriptFactChecker)).Count);
        Assert.Contains("This proves rates will be cut", script.Checker.Prompts[0], StringComparison.Ordinal);
        Assert.Contains(S.RatesSource, script.Checker.Prompts[0], StringComparison.Ordinal);

        // Each retry carried the previous attempt's findings; then the editor and the packager ran.
        Assert.Contains("S1: sections[0].lines[2]", script.Writer.Prompts[1], StringComparison.Ordinal);
        Assert.Contains("'proves' claims a cause", script.Writer.Prompts[2], StringComparison.Ordinal);
        Assert.Single(script.Editor.Prompts);
        Assert.Contains("Some economists expect", Assert.Single(await ArtifactsAsync(app, runId, StudioArtifacts.Script)).Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR403_FR393_editor_routes_rerun_research_then_write_with_their_reasons_as_feedback()
    {
        const string researchReason = "Source s2 is from 2024; find newer data";
        const string writeReason = "The hook buries the number; lead with it";
        var script = new Script
        {
            Editor = Script.Sequence(StudioAgents.Editor, S.Edit("research", researchReason), S.Edit("write", writeReason), S.Edit()),
        };
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, StudioPack.PackId);
        await SeedProfileAsync(fixture);

        var runId = await RunAsync(app, fixture);

        Assert.Equal(2, script.Researcher.Prompts.Count);
        Assert.Contains(researchReason, script.Researcher.Prompts[1], StringComparison.Ordinal);
        Assert.Equal(3, script.Writer.Prompts.Count);
        Assert.Contains(writeReason, script.Writer.Prompts[2], StringComparison.Ordinal);
        Assert.Equal(3, script.Editor.Prompts.Count);
        Assert.Equal(2, (await RowAsync(app, runId)).Revisions);
        Assert.Equal(EngineGates.VariantSelect, (await PendingGateAsync(app, runId)).Type);
    }

    [Fact]
    public async Task FR403_FR348_a_fourth_backward_move_raises_an_escalation_and_package_never_runs()
    {
        var script = new Script { Editor = Script.Sequence(StudioAgents.Editor, S.Edit("write", "Again: tighten the middle")) };
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, StudioPack.PackId);
        await SeedProfileAsync(fixture);

        var runId = await RunAsync(app, fixture);

        Assert.Equal(4, script.Editor.Prompts.Count);
        Assert.Equal(4, script.Writer.Prompts.Count);
        Assert.Equal(EngineGates.Escalation, (await PendingGateAsync(app, runId)).Type);
        Assert.Empty(script.Packager.Prompts);
        Assert.Empty(await ArtifactsAsync(app, runId, StudioArtifacts.Package));
        Assert.Equal(3, (await RowAsync(app, runId)).Revisions);
    }

    [Fact]
    public async Task FR404_v2_breaks_P1_and_is_retried_with_feedback_and_the_owner_picks_v3_for_the_production_pack()
    {
        var script = new Script();
        await using var app = App(script);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, StudioPack.PackId);
        await SeedProfileAsync(fixture);

        var runId = await RunAsync(app, fixture);

        var v2 = script.Packager.Prompts.Where(p => VariantOf(p) == "v2").ToList();
        Assert.Equal(2, v2.Count);
        Assert.Contains("P1: title is 9 characters; write 20–70", v2[1], StringComparison.Ordinal);
        Assert.Single(script.Packager.Prompts, p => VariantOf(p) == "v1");
        Assert.Single(script.Packager.Prompts, p => VariantOf(p) == "v3");
        var variants = (await ArtifactsAsync(app, runId, StudioArtifacts.Package)).Where(a => a.Variant is not null).ToList();
        Assert.Equal(["v1", "v2", "v3"], variants.Select(v => v.Variant!).Order(StringComparer.Ordinal));
        using (var v2Package = JsonDocument.Parse(variants.Single(v => v.Variant == "v2").Content))
        {
            Assert.Equal(S.TitleV2, v2Package.RootElement.GetProperty("title").GetString());
        }


        await PickAsync(app, fixture, runId, "v3");

        var pack = Assert.Single(await ArtifactsAsync(app, runId, StudioArtifacts.ProductionPack));
        Assert.StartsWith($"# {S.TitleV3}\n", pack.Content, StringComparison.Ordinal);
        Assert.Contains("Review before publishing: Tevrin publishes nothing.", pack.Content, StringComparison.Ordinal);
        Assert.Contains("> Fact-checker warnings: 1", pack.Content, StringComparison.Ordinal);
        Assert.Equal(StudioGates.PublishApproval, (await PendingGateAsync(app, runId)).Type);
    }
}
