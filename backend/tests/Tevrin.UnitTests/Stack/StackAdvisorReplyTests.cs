using System.Text.Json.Nodes;
using Tevrin.Domain.Common;
using Tevrin.Domain.Stack;
using static Tevrin.UnitTests.Stack.StackAdvisorTestData;

namespace Tevrin.UnitTests.Stack;

/// <summary>FR-642, §4.138 rules 1, 2 and 5: what the Stack Advisor may answer.</summary>
public class StackAdvisorReplyTests
{
    private static IReadOnlyList<string> Rejected(JsonNode reply, StackVcsPick? vcs = null) => Rejected(reply.ToJsonString(), vcs);

    private static IReadOnlyList<string> Rejected(string reply, StackVcsPick? vcs = null)
    {
        var result = StackAdvisor.CheckReply(reply, StackTestCatalog.Catalog, vcs ?? OnGitHub);
        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCodes.StackProfileInvalid, result.Error!.Code);
        return result.Error.Details;
    }

    [Fact]
    public void FR642_A_valid_answer_has_one_option_per_layer_with_reasons_alternatives_and_gaps()
    {
        var reply = NextJs().With("data", "data-prisma", "data-drizzle");
        reply["uncovered"] = new JsonArray(new JsonObject { ["part"] = "A mobile app", ["note"] = "Only the web app is built." });
        reply["originModel"] = "same-origin";

        var advice = Advice(reply);

        Assert.True(advice.Fits);
        Assert.Equal(StackAdvisor.Choices, advice.Layers.Keys);
        Assert.Equal(("data-prisma", "Reason for data-prisma."), (advice.Layers["data"].Option, advice.Layers["data"].Reason));
        Assert.Equal([new StackAdvicePick("data-drizzle", "Reason for data-drizzle.")], advice.Layers["data"].Alternatives);
        Assert.Equal([new StackAdviceGap("A mobile app", "Only the web app is built.")], advice.Uncovered);
        Assert.Equal("same-origin", advice.OriginModel);
    }

    [Fact]
    public void FR642_An_answer_in_a_json_fence_is_read() =>
        Assert.True(StackAdvisor.CheckReply($"```json\n{NextJs().ToJsonString()}\n```", StackTestCatalog.Catalog, OnGitHub).IsSuccess);

    [Theory]
    [InlineData("Use Next.js.")]
    [InlineData("{ not json }")]
    [InlineData("""{"fits": true, "layers": "none"}""")]
    public void FR642_An_answer_that_isnt_the_JSON_object_is_STACK_PROFILE_INVALID(string reply) =>
        Assert.StartsWith("reply:", Assert.Single(Rejected(reply)), StringComparison.Ordinal);

    [Theory]
    [InlineData("backend", "be-django")]
    [InlineData("frontend", "be-aspnet")] // another layer's option
    [InlineData("databaseHost", "neon")]
    public void FR642_An_option_outside_the_layers_catalog_is_rejected(string layer, string option) =>
        Assert.Contains(Rejected(NextJs().With(layer, option)), d => d.StartsWith($"layers.{layer}.option: '{option}' is not an option", StringComparison.Ordinal));

    [Fact]
    public void FR642_Every_problem_is_reported_at_once()
    {
        var reply = NextJs().With("data", "data-prisma", "data-drizzle", "data-prisma", "data-mongo");
        reply["layers"]!.AsObject().Remove("backendHost");
        reply["layers"]!["frontend"]!["reason"] = " ";
        reply["summary"] = null;
        reply["originModel"] = "everywhere";

        var details = Rejected(reply);

        Assert.Contains("summary: is required.", details);
        Assert.Contains("layers.frontend.reason: is required.", details);
        Assert.Contains(details, d => d.StartsWith("layers.backendHost: is required", StringComparison.Ordinal));
        Assert.Contains("layers.data.alternatives[1].option: 'data-prisma' is already named in this layer.", details);
        Assert.Contains(details, d => d.StartsWith("layers.data.alternatives[2].option: 'data-mongo'", StringComparison.Ordinal));
        Assert.Contains("layers.data.alternatives: may have at most 2.", details);
        Assert.Contains(details, d => d.StartsWith("originModel: 'everywhere'", StringComparison.Ordinal));
    }

    [Fact]
    public void FR642_Options_that_dont_fit_together_are_rejected_with_the_catalogs_rule()
    {
        Assert.Contains(Rejected(NextJs().With("data", "data-sqlalchemy")), d => d.Contains("R3", StringComparison.Ordinal));
        Assert.Contains(Rejected(AspNetApi("deploy-vercel")), d => d.StartsWith("backendHost: 'deploy-vercel' doesn't fit (R7", StringComparison.Ordinal));
    }

    [Fact]
    public void FR642_An_alternative_the_catalog_forbids_for_the_picks_is_rejected() =>
        Assert.StartsWith(
            "layers.backendHost.alternatives: 'deploy-vercel' doesn't fit (R7",
            Assert.Single(Rejected(AspNetApi().With("backendHost", "deploy-render", "deploy-vercel"))),
            StringComparison.Ordinal);

    [Fact]
    public void FR642_The_repositorys_host_counts_when_checking_the_fit() =>
        Assert.Contains(
            Rejected(NextJs(), new StackVcsPick(StackPinning.GitLabVcs, Guid.NewGuid(), SelfManaged: true)),
            d => d.Contains("R9", StringComparison.Ordinal));

    [Fact]
    public void FR642_None_is_an_answer_for_a_layer_the_brief_doesnt_need()
    {
        var advice = Advice(Reply("fe-vanilla", "none", "none", "deploy-github-pages", "none", "none"));

        Assert.Equal("none", advice.Layers["data"].Option);
    }

    [Fact]
    public void FR642_Nothing_fits_needs_what_isnt_covered_and_no_layers()
    {
        var reply = new JsonObject
        {
            ["fits"] = false,
            ["summary"] = "It is firmware.",
            ["uncovered"] = new JsonArray(new JsonObject { ["part"] = "Firmware", ["note"] = "No option builds it." }),
        };

        var advice = Advice(reply);
        Assert.False(advice.Fits);
        Assert.Empty(advice.Layers);

        reply["uncovered"] = new JsonArray();
        Assert.StartsWith("uncovered:", Assert.Single(Rejected(reply)), StringComparison.Ordinal);
    }

    [Fact]
    public void FR642_The_corrective_feedback_has_every_reason_and_every_allowed_option()
    {
        var error = StackAdvisor.CheckReply(NextJs().With("backend", "be-django").ToJsonString(), StackTestCatalog.Catalog, OnGitHub).Error!;

        var feedback = StackAdvisor.CorrectiveFeedback(error, StackTestCatalog.Catalog);

        Assert.StartsWith(StackAdvisor.RejectedPrefix, feedback, StringComparison.Ordinal);
        Assert.Contains("- layers.backend.option: 'be-django' is not an option of backend", feedback, StringComparison.Ordinal);
        Assert.Contains("- backend: be-aspnet, be-spring-boot, be-fastapi, be-express, be-nestjs, none", feedback, StringComparison.Ordinal);
        Assert.Contains("- databaseHost: supabase, render-postgres, railway-postgres, external, none", feedback, StringComparison.Ordinal);
    }

    [Fact]
    public void FR642_The_catalog_text_names_every_option_and_the_rules()
    {
        var text = StackAdvisor.CatalogText(StackTestCatalog.Catalog);

        foreach (var option in StackAdvisor.Choices.SelectMany(c => StackTestCatalog.Catalog.Choice(c).Options))
        {
            Assert.Contains($"- {option.Id}: ", text, StringComparison.Ordinal);
        }

        Assert.Contains("- data-sqlalchemy (data) not allowed unless backend is be-fastapi", text, StringComparison.Ordinal);
        Assert.Contains("- originModel", text, StringComparison.Ordinal);
    }
}
