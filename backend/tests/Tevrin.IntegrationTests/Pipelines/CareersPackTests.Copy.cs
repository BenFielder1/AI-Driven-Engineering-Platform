using System.Net.Http.Json;
using Tevrin.Api.Features.Packs;
using Tevrin.IntegrationTests.Support;
using Tevrin.Packs.Careers;
using static Tevrin.IntegrationTests.Pipelines.CareersFlowSamples;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-624 (1.1.0 M131): a project copy of the careers pack runs end to end on the Fake provider: the edited
/// <c>cv-tailor</c> prompt is what the provider gets, the copy's rules and the fact-checker's <c>{{STAGE_ID}}</c> context
/// (kept from the official pack) work, and the run is pinned to the copy's version.
/// </summary>
public sealed partial class CareersPackTests
{
    private const string OnePage = "Keep the CV to one page, whatever the posting.";

    /// <summary>Edits the project's <c>cv-tailor</c> prompt, which makes the project copy.</summary>
    private static async Task EditTailorAsync(ProjectFixture fixture)
    {
        var path = $"/api/engine-projects/{fixture.Project.Id}/pack/agents/{CareersAgents.CvTailor}";
        var agent = await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Viewer.Client.GetAsync(path, Ct));
        await ProjectApi.ReadAsync<PackAgentDto>(
            await fixture.Contributor.Client.PutAsJsonAsync(path, new { title = agent.Title, prompt = agent.Prompt + "\n\n" + OnePage, version = agent.Version }, Ct));
    }

    [Fact]
    public async Task FR624_a_careers_copy_runs_its_agents_with_the_edited_cv_tailor_prompt()
    {
        var script = new Script();
        await using var app = App(script);
        using var edited = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        using var other = await ProjectApi.EngineFixtureAsync(app, CareersPack.PackId);
        await EditTailorAsync(edited);
        await SeedSourcesAsync(edited);

        var runId = await RunAsync(app, edited, Posting(InitechUrl));

        var row = await RowAsync(app, runId);
        Assert.NotNull(row.PackVersionId);
        Assert.Equal(CareersPack.ApplicationPipelineId, row.PipelineId);
        var why = await AgentJobs.WhyAsync(app, edited.Project.Id, runId);
        Assert.True((await RunsOfAsync(app, runId, CareersAgents.CvTailor)).Count == 1, why);
        Assert.Contains(OnePage, Assert.Single(script.Tailor.Prompts), StringComparison.Ordinal);
        Assert.Single(await RunsOfAsync(app, runId, CareersAgents.CvFactChecker)); // its prompt needs {{STAGE_ID}}

        // The other project still runs the official pack, with the official prompt.
        await SeedSourcesAsync(other);
        var officialRun = await RunAsync(app, other, Posting(InitechUrl));
        Assert.Null((await RowAsync(app, officialRun)).PackVersionId);
        Assert.Equal(2, script.Tailor.Prompts.Count);
        Assert.Single(script.Tailor.Prompts, p => p.Contains(OnePage, StringComparison.Ordinal));
    }
}
