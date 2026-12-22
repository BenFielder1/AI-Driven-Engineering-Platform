using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Analysis;
using Tevrin.Api.Features.Artifacts;
using Tevrin.Api.Features.Projects;
using Tevrin.Api.Features.Stack;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Lifecycle;
using Tevrin.Domain.Sdlc;
using Tevrin.Domain.Stack;
using Tevrin.Infrastructure.Agents;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Analysis;

/// <summary>
/// FR-641–FR-645 (§4.138): a new Local project without code asks for a recommendation, with the Fake provider (its Stack
/// Advisor recommends Next.js on Vercel with Supabase, or follows a <c>[fake-advice:…]</c> marker in the brief).
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class StackRecommendationTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> CreateAsync(HttpClient client, string brief = "A booking app for a village hall.", object? stack = null) =>
        client.PostAsJsonAsync(
            "/api/projects",
            new { name = ProjectApi.UniqueName("advise"), idea = brief, git = new { provider = "local" }, stack, stackSource = "recommend" },
            Ct);

    private async Task<ProjectDto> RecommendedAsync(ApiSession owner, string brief = "A booking app for a village hall.")
    {
        var project = await ProjectApi.ReadAsync<ProjectDto>(await CreateAsync(owner.Client, brief), HttpStatusCode.Created);
        await AgentJobs.RunQueuedAsync(factory, project.Id);
        return project;
    }

    private static async Task<AnalysisDto> AnalysisAsync(HttpClient client, Guid projectId) =>
        await ProjectApi.ReadAsync<AnalysisDto>(await client.GetAsync(new Uri($"/api/projects/{projectId}/analysis", UriKind.Relative), Ct));

    private static Task<HttpResponseMessage> RunAsync(HttpClient client, Guid projectId, object? body = null) =>
        body is null
            ? client.PostAsync(new Uri($"/api/projects/{projectId}/analysis/run", UriKind.Relative), null, Ct)
            : client.PostAsJsonAsync($"/api/projects/{projectId}/analysis/run", body, Ct);

    private Task ConnectAsync(Guid userId, PlatformProvider provider, PlatformConnectionStatus status = PlatformConnectionStatus.Valid, DateTimeOffset? expiresAt = null) =>
        ProjectApi.WithDbAsync(factory, async db =>
        {
            db.PlatformConnections.Add(new PlatformConnection
            {
                UserId = userId,
                Provider = provider,
                Label = "Secret label",
                AccountName = "secret-account",
                SecretEncrypted = "not-a-real-ciphertext",
                Last4 = "ab12",
                ExpiresAt = expiresAt,
                Status = status,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(Ct);
        });

    private static StackAdviceLayerDto Layer(AnalysisDto analysis, string layer) => analysis.Recommendation!.Layers.Single(l => l.Layer == layer);

    // ---------------------------------------------------------------- FR-641: creation

    [Fact]
    public async Task FR641_A_new_project_that_asks_for_a_recommendation_starts_in_analysis_with_the_advisor_queued_and_no_repository_analyst()
    {
        using var owner = await ApiSession.RegisterAsync(factory);

        var project = await ProjectApi.ReadAsync<ProjectDto>(await CreateAsync(owner.Client), HttpStatusCode.Created);

        Assert.Equal(Phase.Analysis, project.CurrentPhase);
        Assert.Equal(SdlcJobTypes.StackAnalysis, Assert.Single(await LifecycleSeed.JobsAsync(factory, project.Id)).Type);
        var version = await ProjectApi.WithDbAsync(factory, db => db.ReleaseVersions.AsNoTracking().SingleAsync(v => v.Id == project.ReleaseVersionId, Ct));
        Assert.Equal((StackSource.Recommend, (string?)null), (version.StackSource, version.StackComposition));
        Assert.Equal("recommend", await ProjectApi.WithDbAsync(factory, db => db.Database.SqlQuery<string>($"SELECT stack_source AS \"Value\" FROM release_versions WHERE id = {version.Id}").SingleAsync(Ct)));
    }

    [Fact]
    public async Task FR641_A_stack_sent_alongside_recommend_is_VALIDATION_and_creates_nothing()
    {
        using var owner = await ApiSession.RegisterAsync(factory);

        var body = await Problems.AssertAsync(await CreateAsync(owner.Client, stack: new { frontend = new { pack = "fe-vue" } }), HttpStatusCode.BadRequest, ErrorCodes.Validation);

        Assert.True(body.GetProperty("errors").TryGetProperty("stackSource", out _));
        Assert.False(await ProjectApi.WithDbAsync(factory, db => db.ProjectMembers.AnyAsync(m => m.UserId == owner.User!.Id, Ct)));
    }

    [Fact]
    public async Task FR641_Recommend_with_an_existing_code_import_is_VALIDATION_and_creates_nothing()
    {
        var root = Path.Combine(Path.GetTempPath(), "tevrin-tests-advise", Guid.NewGuid().ToString("N"));
        var repo = Path.Combine(root, "code");
        Directory.CreateDirectory(repo);
        try
        {
            await TestGit.RunAsync(repo, Ct, "init", "-q", "-b", "main");
            await File.WriteAllTextAsync(Path.Combine(repo, "README.md"), "# Code\n", Ct);
            await TestGit.RunAsync(repo, Ct, "add", ".");
            await TestGit.RunAsync(repo, Ct, "commit", "-q", "-m", "First");
            await using var app = factory.WithWebHostBuilder(b => b.UseSetting("Git:Local:ImportRoot", root));
            using var owner = await ApiSession.RegisterAsync(app);

            var response = await owner.Client.PostAsJsonAsync(
                "/api/projects",
                new
                {
                    name = ProjectApi.UniqueName("advise"),
                    idea = "Add sharing.",
                    source = "import",
                    git = new { mode = "local", localSourcePath = "code" },
                    import = new { releasedTag = (string?)null, developmentVersion = "0.1.0" },
                    stackSource = "recommend",
                },
                Ct);

            var body = await Problems.AssertAsync(response, HttpStatusCode.BadRequest, ErrorCodes.Validation);
            Assert.True(body.GetProperty("errors").TryGetProperty("stackSource", out _));
            Assert.False(await ProjectApi.WithDbAsync(app, db => db.ProjectMembers.AnyAsync(m => m.UserId == owner.User!.Id, Ct)));
        }
        finally
        {
            TestGit.DeleteTree(root);
        }
    }

    // ---------------------------------------------------------------- FR-642–FR-644: the recommendation

    [Fact]
    public async Task FR642_FR643_FR644_The_page_shows_the_choices_reasons_and_connections_and_the_prompt_has_provider_names_only()
    {
        var capture = new Stack.CompositionAgentTests.CapturingResponder(new FakeStackAdvisorResponder());
        await using var app = AgentJobs.WithResponders(factory, capture);
        using var owner = await ApiSession.RegisterAsync(app);
        await ConnectAsync(owner.User!.Id, PlatformProvider.Netlify);
        await ConnectAsync(owner.User.Id, PlatformProvider.Vercel, expiresAt: DateTimeOffset.UtcNow.AddDays(-1));
        await ConnectAsync(owner.User.Id, PlatformProvider.Render, PlatformConnectionStatus.Invalid);
        var project = await ProjectApi.ReadAsync<ProjectDto>(await CreateAsync(owner.Client), HttpStatusCode.Created);
        await AgentJobs.RunQueuedAsync(app, project.Id);

        var prompt = string.Join('\n', Assert.Single(capture.Requests).Messages.Select(m => m.Content));
        Assert.Contains("<connected_providers>\n- Netlify (platform)\n</connected_providers>", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", prompt, StringComparison.OrdinalIgnoreCase);

        var analysis = await AnalysisAsync(owner.Client, project.Id);
        Assert.Equal((StackSource.Recommend, false, StackAnalysisRunState.Succeeded), (analysis.StackSource, analysis.HasExistingCode, analysis.Run!.Status));
        Assert.True(analysis.CanApprove);
        Assert.True(analysis.Recommendation!.Fits);
        var host = Layer(analysis, "frontendHost");
        Assert.Equal(("deploy-netlify", StackConnectionState.Connected, "netlify"), (host.Option, host.Connection, host.Provider!.Provider));
        Assert.Equal("deploy-vercel", host.Alternatives[0].Option);
        var data = Layer(analysis, "data");
        Assert.False(string.IsNullOrWhiteSpace(data.Reason));
        Assert.Equal("data-drizzle", Assert.Single(data.Alternatives).Option);
        Assert.Equal((StackConnectionState.NeedsConnection, "supabase"), (Layer(analysis, "databaseHost").Connection, Layer(analysis, "databaseHost").Provider!.Provider));
        Assert.Equal(["supabase"], analysis.Recommendation.MissingConnections.Select(p => p.Provider));
        Assert.Single(await LifecycleSeed.EventsAsync(app, project.Id, EventTypes.StackProfileCreated));

        // FR-644: a connection added since shows on the next read, without another run.
        await ConnectAsync(owner.User.Id, PlatformProvider.Supabase);
        var after = await AnalysisAsync(owner.Client, project.Id);
        Assert.Equal(StackConnectionState.Connected, Layer(after, "databaseHost").Connection);
        Assert.Empty(after.Recommendation!.MissingConnections);
        Assert.Equal(analysis.Profile!.Version, after.Profile!.Version);
    }

    [Fact]
    public async Task FR642_Two_invalid_answers_fail_the_run_with_STACK_PROFILE_INVALID_and_the_Owner_can_ask_again()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var project = await RecommendedAsync(owner, $"A booking app. {FakeStackAdvisorResponder.InvalidMarker}");

        var analysis = await AnalysisAsync(owner.Client, project.Id);
        Assert.Equal((StackAnalysisRunState.Failed, ErrorCodes.StackProfileInvalid), (analysis.Run!.Status, analysis.Run.ErrorCode));
        Assert.Null(analysis.Profile);
        Assert.Null(analysis.Recommendation);
        Assert.Equal(2, (await AgentJobs.RunsAsync(factory, project.Id)).Count(r => r.Agent == SdlcAgents.StackAdvisor));

        await ProjectApi.ReadAsync<StackAnalysisQueuedDto>(await RunAsync(owner.Client, project.Id, new { mode = "recommend" }), HttpStatusCode.Accepted);
        await Problems.AssertAsync(await RunAsync(owner.Client, project.Id), HttpStatusCode.Conflict, ErrorCodes.InvalidState);
    }

    [Fact]
    public async Task FR642_Nothing_fits_says_so_and_cant_be_approved_until_the_Owner_chooses_the_stack()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var project = await RecommendedAsync(owner, $"Sensor firmware. {FakeStackAdvisorResponder.NothingFitsMarker}");

        var analysis = await AnalysisAsync(owner.Client, project.Id);
        Assert.False(analysis.Recommendation!.Fits);
        Assert.NotEmpty(analysis.Recommendation.Uncovered);
        Assert.False(analysis.CanApprove);
        await Problems.AssertAsync(
            await owner.Client.PostAsJsonAsync($"/api/projects/{project.Id}/artifacts/{analysis.Profile!.ArtifactId}/approve", new { }, Ct),
            HttpStatusCode.Conflict,
            ErrorCodes.StackProfileIncomplete);
    }

    // ---------------------------------------------------------------- FR-644, FR-645: edit, approve, ask again

    [Fact]
    public async Task FR644_FR645_An_edit_keeps_the_recommendation_and_approval_with_a_missing_connection_pins_the_stack_and_opens_refinement()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var project = await RecommendedAsync(owner);
        var draft = (await AgentJobs.ArtifactsAsync(factory, project.Id, SdlcArtifacts.StackProfile)).Single();
        var document = StackProfile.Parse(draft.Content).Value.Document;
        await Problems.AssertAsync(await LifecycleSeed.AdvanceAsync(owner.Client, project.Id), HttpStatusCode.Conflict, ErrorCodes.PhasePreconditionFailed);

        // The client's edit leaves the recommendation out; the server keeps it.
        var edited = await ProjectApi.ReadAsync<ArtifactDto>(
            await owner.Client.PostAsJsonAsync(
                $"/api/projects/{project.Id}/artifacts/stack_profile",
                new { content = StackProfile.Render("Edited.", document with { Hosts = document.Hosts with { FrontendHost = "deploy-render" }, Recommendation = null }), baseVersion = 1 },
                Ct),
            HttpStatusCode.Created);
        var analysis = await AnalysisAsync(owner.Client, project.Id);
        var host = Layer(analysis, "frontendHost");
        Assert.Equal(("deploy-render", "deploy-vercel", true, StackConnectionState.NeedsConnection), (host.Option, host.RecommendedOption, host.Changed, host.Connection));

        var approved = await owner.Client.PostAsJsonAsync($"/api/projects/{project.Id}/artifacts/{edited.Id}/approve", new { }, Ct);

        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        var stack = await ProjectApi.ReadAsync<ProjectStackDto>(await owner.Client.GetAsync(new Uri($"/api/projects/{project.Id}/stack", UriKind.Relative), Ct));
        Assert.Equal(("fe-nextjs", "deploy-render"), (stack.Composition!.Frontend!.Pack, stack.Composition.Deploy.FrontendHost));
        Assert.Equal(HttpStatusCode.OK, (await LifecycleSeed.AdvanceAsync(owner.Client, project.Id)).StatusCode);
        Assert.Equal(Phase.Refinement, (await LifecycleSeed.ProjectAsync(factory, project.Id)).CurrentPhase);
    }

    [Fact]
    public async Task FR645_Asking_again_after_approval_makes_a_second_version_that_becomes_current_once_approved()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var project = await RecommendedAsync(owner);
        var first = (await AnalysisAsync(owner.Client, project.Id)).Profile!;
        Assert.Equal(HttpStatusCode.OK, (await owner.Client.PostAsJsonAsync($"/api/projects/{project.Id}/artifacts/{first.ArtifactId}/approve", new { }, Ct)).StatusCode);

        await ProjectApi.ReadAsync<StackAnalysisQueuedDto>(await RunAsync(owner.Client, project.Id, new { mode = "recommend" }), HttpStatusCode.Accepted);
        await AgentJobs.RunQueuedAsync(factory, project.Id);

        var second = (await AnalysisAsync(owner.Client, project.Id)).Profile!;
        Assert.Equal((2, ArtifactStatus.Draft), (second.Version, second.Status));
        Assert.Equal(HttpStatusCode.OK, (await owner.Client.PostAsJsonAsync($"/api/projects/{project.Id}/artifacts/{second.ArtifactId}/approve", new { }, Ct)).StatusCode);
        var versions = await AgentJobs.ArtifactsAsync(factory, project.Id, SdlcArtifacts.StackProfile);
        Assert.Equal(second.ArtifactId, versions.Where(a => a.Status == ArtifactStatus.Locked).MaxBy(a => a.Version)!.Id);
    }

    [Fact]
    public async Task FR645_Rejecting_a_recommendation_reruns_the_Stack_Advisor_with_the_comment()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var project = await RecommendedAsync(owner);
        var draft = (await AnalysisAsync(owner.Client, project.Id)).Profile!;

        Assert.Equal(HttpStatusCode.OK, (await owner.Client.PostAsJsonAsync($"/api/projects/{project.Id}/artifacts/{draft.ArtifactId}/reject", new { comment = "Use Drizzle." }, Ct)).StatusCode);
        await AgentJobs.RunQueuedAsync(factory, project.Id);

        var rejected = LifecycleSeed.Payload(Assert.Single(await LifecycleSeed.EventsAsync(factory, project.Id, EventTypes.ArtifactRejected)).Payload);
        Assert.Equal(SdlcAgents.StackAdvisor, rejected.GetProperty("rerunAgent").GetString());
        var rerun = (await AgentJobs.RunsAsync(factory, project.Id)).Last(r => r.Agent == SdlcAgents.StackAdvisor);
        Assert.Equal("Use Drizzle.", rerun.UserFeedback);
        Assert.Equal((2, ArtifactStatus.Draft), ((await AnalysisAsync(owner.Client, project.Id)).Profile!.Version, (await AnalysisAsync(owner.Client, project.Id)).Profile!.Status));
    }

    // ---------------------------------------------------------------- POST /analysis/run

    [Fact]
    public async Task FR645_Only_an_Owner_asks_for_a_recommendation()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var project = await RecommendedAsync(owner);
        using var contributor = await ApiSession.RegisterAsync(factory);
        using var viewer = await ApiSession.RegisterAsync(factory);
        using var outsider = await ApiSession.RegisterAsync(factory);
        using var anonymous = new ApiSession(factory);
        await ProjectApi.AddMemberInDbAsync(factory, project.Id, contributor.User!.Id, ProjectRole.Contributor);
        await ProjectApi.AddMemberInDbAsync(factory, project.Id, viewer.User!.Id, ProjectRole.Viewer);

        await Problems.AssertAsync(await RunAsync(contributor.Client, project.Id), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await RunAsync(contributor.Client, project.Id, new { mode = "recommend" }), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await RunAsync(viewer.Client, project.Id, new { mode = "recommend" }), HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        await Problems.AssertAsync(await RunAsync(outsider.Client, project.Id, new { mode = "recommend" }), HttpStatusCode.NotFound, ErrorCodes.NotFound);
        await Problems.AssertAsync(await RunAsync(anonymous.Client, project.Id, new { mode = "recommend" }), HttpStatusCode.Unauthorized, ErrorCodes.Unauthenticated);
        Assert.NotNull((await AnalysisAsync(viewer.Client, project.Id)).Recommendation);
    }

    [Fact]
    public async Task FR645_A_mode_other_than_the_versions_is_WRONG_PHASE_and_manual_is_VALIDATION()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var recommended = await RecommendedAsync(owner);
        var manual = await ProjectApi.CreateAsync(owner.Client);

        await Problems.AssertAsync(await RunAsync(owner.Client, recommended.Id, new { mode = "infer" }), HttpStatusCode.Conflict, ErrorCodes.WrongPhase);
        await Problems.AssertAsync(await RunAsync(owner.Client, recommended.Id, new { mode = "manual" }), HttpStatusCode.BadRequest, ErrorCodes.Validation);
        await Problems.AssertAsync(await RunAsync(owner.Client, manual.Id, new { mode = "recommend" }), HttpStatusCode.Conflict, ErrorCodes.WrongPhase);
        Assert.Null((await AnalysisAsync(owner.Client, manual.Id)).Recommendation);
    }

    [Fact]
    public async Task FR26_FR645_Asking_with_the_token_budget_used_up_is_BUDGET_EXCEEDED_naming_the_advisor()
    {
        using var owner = await ApiSession.RegisterAsync(factory);
        var project = await RecommendedAsync(owner);
        await ProjectApi.WithDbAsync(factory, db => db.Projects.Where(p => p.Id == project.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.TokenBudget, 1).SetProperty(p => p.TokensUsed, 1), Ct));

        await Problems.AssertAsync(await RunAsync(owner.Client, project.Id), HttpStatusCode.Conflict, ErrorCodes.BudgetExceeded);

        var refused = LifecycleSeed.Payload((await LifecycleSeed.EventsAsync(factory, project.Id, EventTypes.BudgetExceeded)).Last().Payload);
        Assert.Equal(SdlcAgents.StackAdvisor, refused.GetProperty("agent").GetString());
    }
}
