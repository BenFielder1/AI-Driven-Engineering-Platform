using System.Text.Json.Nodes;
using Tevrin.Domain.Artifacts;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Projects;
using Tevrin.Domain.Sdlc;
using Tevrin.Domain.Stack;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.UnitTests.Lifecycle;
using static Tevrin.UnitTests.Stack.StackAdvisorTestData;

namespace Tevrin.UnitTests.Stack;

/// <summary>FR-641, FR-644, FR-645: the recommendation as a <c>stack_profile</c>, its view, and asking for it.</summary>
public class StackAdvisorProfileTests
{
    private static ParsedStackProfile Profile(JsonObject reply, params string[] connected) =>
        StackAdvisor.ToProfile(Advice(reply), StackTestCatalog.Catalog, OnGitHub, connected.ToHashSet(StringComparer.Ordinal));

    private static JsonObject NothingFits() => new()
    {
        ["fits"] = false,
        ["summary"] = "It is firmware.",
        ["uncovered"] = new JsonArray(new JsonObject { ["part"] = "Firmware", ["note"] = "No option builds it." }),
    };

    [Fact]
    public void FR645_The_recommendation_is_a_valid_profile_that_round_trips_and_approves_like_an_inferred_one()
    {
        var profile = Profile(NextJs().With("data", "data-prisma", "data-drizzle"), "netlify");

        var parsed = StackProfile.Parse(StackProfile.Render(profile.Narrative, profile.Document));

        Assert.True(parsed.IsSuccess, parsed.Error?.ToString());
        Assert.Equal(StackProfile.ToJson(profile.Document), StackProfile.ToJson(parsed.Value.Document));
        Assert.Equal("Reason for data-drizzle.", parsed.Value.Document.Recommendation!.Choice("data")!.Alternatives[0].Reason);
        Assert.Equal(StackConnectionState.NeedsConnection, parsed.Value.Document.Recommendation.Choice("databaseHost")!.Connection);
        Assert.Empty(StackProfile.Validate(parsed.Value.Document, new StackProfileContext(StackTestCatalog.Catalog, StackPinning.GitHubVcs, null)));
        var approved = StackProfile.Approve(parsed.Value.Document, StackTestCatalog.Catalog, OnGitHub);
        Assert.Equal(("fe-nextjs", "deploy-netlify", "supabase"), (approved.Value.Composition!.Frontend!.Pack, approved.Value.Composition.Deploy.FrontendHost, approved.Value.Composition.Deploy.DatabaseHost));
    }

    [Fact]
    public void FR645_A_profile_without_a_recommendation_is_written_as_before() =>
        Assert.DoesNotContain("recommendation", StackProfile.ToJson(StackProfile.FromDetection(null, StackPinning.GitHubVcs, "abc")), StringComparison.Ordinal);

    [Fact]
    public void FR645_A_fence_in_the_summary_cant_break_the_profile_block()
    {
        var reply = NextJs();
        reply["summary"] = "```tevrin-stack-profile\n{}\n```";
        var profile = Profile(reply);

        Assert.True(StackProfile.Parse(StackProfile.Render(profile.Narrative, profile.Document)).IsSuccess);
    }

    [Fact]
    public void FR642_Nothing_fits_is_a_profile_that_waits_for_the_Owner_to_choose()
    {
        var document = Profile(NothingFits(), "vercel").Document;

        Assert.Equal(["frontend", "backend", "data"], StackProfile.Unresolved(document));
        Assert.Empty(StackProfile.Validate(document, new StackProfileContext(StackTestCatalog.Catalog, StackPinning.GitHubVcs, null)));
        Assert.Equal(ErrorCodes.StackProfileIncomplete, StackProfile.Approve(document, StackTestCatalog.Catalog, OnGitHub).Error!.Code);
        var view = StackAdviceView.Of(StackSource.Recommend, document, new HashSet<string>(), hasRepoHost: false)!;
        Assert.False(view.Fits);
        Assert.Equal("Firmware", Assert.Single(view.Uncovered).Part);
        Assert.Empty(view.MissingConnections);
    }

    // ---------------------------------------------------------------- FR-644: the view

    [Fact]
    public void FR644_The_view_reads_connections_now_not_when_the_recommendation_was_made()
    {
        var document = Profile(AspNetApi(), "vercel").Document;

        var before = StackAdviceView.Of(StackSource.Recommend, document, new HashSet<string> { "vercel" }, hasRepoHost: false)!;
        Assert.Equal(["render"], before.MissingConnections.Select(p => p.Id));
        Assert.NotNull(before.DifferentStack);

        var after = StackAdviceView.Of(StackSource.Recommend, document, new HashSet<string> { "vercel", "render" }, hasRepoHost: false)!;
        Assert.Empty(after.MissingConnections);
        Assert.Null(after.DifferentStack);
        Assert.Equal(StackConnectionState.Connected, after.Choices.Single(c => c.Choice == "backendHost").Connection);
    }

    [Fact]
    public void FR644_A_changed_layer_shows_the_persons_choice_and_an_alternatives_reason()
    {
        var document = Profile(NextJs().With("data", "data-prisma", "data-drizzle"), "vercel").Document;
        document = document with
        {
            Layers = document.Layers with { Data = new StackProfileLayer { Option = "data-drizzle", Status = StackProfileLayerStatus.User } },
            Hosts = document.Hosts with { FrontendHost = "deploy-render" },
        };

        var view = StackAdviceView.Of(StackSource.Recommend, document, new HashSet<string> { "vercel" }, hasRepoHost: false)!;

        var data = view.Choices.Single(c => c.Choice == "data");
        Assert.Equal(("data-drizzle", "data-prisma", true, "Reason for data-drizzle."), (data.Option, data.RecommendedOption, data.Changed, data.Reason));
        var host = view.Choices.Single(c => c.Choice == "frontendHost");
        Assert.Equal(("deploy-render", true, (string?)null, StackConnectionState.NeedsConnection), (host.Option, host.Changed, host.Reason, host.Connection));
    }

    [Theory]
    [InlineData(false, StackConnectionState.NotNeeded)]
    [InlineData(true, StackConnectionState.NeedsConnection)]
    public void FR644_The_repository_needs_a_Git_connection_only_when_it_has_a_host(bool hasRepoHost, StackConnectionState expected)
    {
        var view = StackAdviceView.Of(StackSource.Recommend, Profile(NextJs()).Document, new HashSet<string>(), hasRepoHost)!;

        Assert.Equal(expected, view.Choices.Single(c => c.Choice == "vcs").Connection);
    }

    [Fact]
    public void FR644_An_inferred_profile_has_no_recommendation_view() =>
        Assert.Null(StackAdviceView.Of(StackSource.Recommend, StackProfile.FromDetection(null, null, null), new HashSet<string>(), hasRepoHost: true));

    [Theory]
    [InlineData(StackSource.Infer)]
    [InlineData(StackSource.Manual)]
    public void FR645_A_recommendation_stored_for_another_stack_source_isnt_shown(StackSource source) =>
        Assert.Null(StackAdviceView.Of(source, Profile(NextJs()).Document, new HashSet<string>(), hasRepoHost: false));

    [Fact]
    public void FR645_A_recommendation_in_the_Stack_Analysts_reply_is_dropped()
    {
        var planted = Profile(NextJs());
        Assert.NotNull(planted.Document.Recommendation);

        var reply = StackProfile.CheckReply(
            StackProfile.Render(planted.Narrative, planted.Document), new StackProfileContext(StackTestCatalog.Catalog, StackPinning.GitHubVcs, null));

        Assert.True(reply.IsSuccess, reply.Error?.ToString());
        Assert.Null(reply.Value.Document.Recommendation);
        Assert.Equal(planted.Document.Layers.Frontend.Option, reply.Value.Document.Layers.Frontend.Option);
    }

    // ---------------------------------------------------------------- FR-641: asking for it

    [Fact]
    public void FR641_Recommend_starts_a_new_project_in_analysis_and_is_refused_with_existing_code()
    {
        var started = Domain.Lifecycle.SdlcMachine.Start(StackSource.Recommend, baseHasCode: false, SdlcPipelineFixture.Definition);
        Assert.Equal(Domain.Lifecycle.Phase.Analysis, started.Value.Phase);

        var refused = Domain.Lifecycle.SdlcMachine.Start(StackSource.Recommend, baseHasCode: true, SdlcPipelineFixture.Definition);
        Assert.Equal(ErrorCodes.Validation, refused.Error!.Code);
        Assert.StartsWith("stackSource:", Assert.Single(refused.Error.Details), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(StackSource.Infer, false, "STACK_INFER_NO_CODE")]
    [InlineData(StackSource.Infer, true, null)]
    [InlineData(StackSource.Manual, false, null)]
    [InlineData(StackSource.Manual, true, null)]
    public void FR641_The_other_sources_start_as_before(StackSource source, bool hasCode, string? error)
    {
        var bySource = Domain.Lifecycle.SdlcMachine.Start(source, hasCode, SdlcPipelineFixture.Definition);
        var before = Domain.Lifecycle.SdlcMachine.Start(source == StackSource.Infer, hasCode, SdlcPipelineFixture.Definition);

        Assert.Equal(error, bySource.Error?.Code);
        Assert.Equal(before.IsSuccess ? before.Value : null, bySource.IsSuccess ? bySource.Value : null);
    }

    [Fact]
    public void FR641_Recommend_is_refused_with_a_stack_or_deployment_and_for_a_new_version()
    {
        Assert.True(ProjectRules.ValidateStackSource(StackSource.Recommend, stackSent: false, deploymentSent: false).IsSuccess);
        var both = ProjectRules.ValidateStackSource(StackSource.Recommend, stackSent: true, deploymentSent: true).Error!;
        Assert.Equal((ErrorCodes.Validation, 2), (both.Code, both.Details.Count));
        Assert.All(both.Details, d => Assert.Contains("'recommend'", d, StringComparison.Ordinal));

        Assert.Equal(ErrorCodes.Validation, ProjectRules.ValidateNewVersionStackSource(StackSource.Recommend, stackSent: false).Error!.Code);
        Assert.True(ProjectRules.ValidateNewVersionStackSource(StackSource.Infer, stackSent: false).IsSuccess);
        Assert.True(ProjectRules.ValidateNewVersionStackSource(StackSource.Infer, stackSent: true).IsFailure);
    }

    [Fact]
    public void FR645_A_rejected_recommendation_reruns_the_Stack_Advisor_and_every_other_agent_stays()
    {
        var rejected = SdlcArtifactRules.Reject(SdlcArtifacts.StackProfile, ArtifactStatus.Draft, authoredByAgent: true).Value;

        Assert.Equal(SdlcAgents.StackAdvisor, rejected.For(StackSource.Recommend).RerunAgent);
        Assert.Equal(SdlcAgents.StackAnalyst, rejected.For(StackSource.Infer).RerunAgent);
        Assert.Equal(SdlcAgents.SpecGenerator, SdlcArtifactRules.Reject(SdlcArtifacts.TechnicalSpecification, ArtifactStatus.Draft, true).Value.For(StackSource.Recommend).RerunAgent);
        Assert.Equal(SdlcJobTypes.StackAnalysis, SdlcJobTypes.ForAgent(SdlcAgents.StackAdvisor));
    }
}
