using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Packs;
using Tevrin.Platform.Domain.Runs;

namespace Tevrin.UnitTests.Runs;

/// <summary>FR-524, §4.122 (1.0.0, M103): which secrets an app's run start checks (only those a stage can reach), with the
/// hosts the version sends them to, and the refusal naming them.</summary>
public sealed class AppRunSecretRulesTests
{
    private const string Pipeline = """
        pipeline: lookup
        version: 1
        title: Lookup
        trigger: { kind: manual }
        approval_modes: [advisory]
        default_approval_mode: advisory
        start: [facts]
        artifacts:
          facts: { title: Facts, format: json, approval: auto_lock, cascade: downstream }
          draft: { title: Draft, format: markdown, approval: auto_lock, cascade: downstream }
        statuses:
          working: { generic: active }
          done:    { generic: completed }
        stages:
          - id: facts
            title: Facts
            status: working
            fetch: market
            output: facts
          - id: draft
            title: Draft
            status: working
            agent: { key: drafter, prompt: lookup.draft, tools: [search] }
            inputs: [facts]
            output: draft
        """;

    private static readonly UserPackTool Search = Tool("search", "https://api.acme.test/search", "SEARCH_KEY");

    private static readonly UserPackTool Unused = Tool("unused", "https://other.acme.test/x", "UNUSED_KEY");

    private static readonly FetchRule Market = new(
        "market",
        new FetchBase("https://data.acme.test", null),
        [new FetchRequest("quote", "/quote", [], [new FetchHeader("Authorization", null, "DATA_KEY")], [])]);

    private static UserPackTool Tool(string key, string url, string secret) =>
        new(key, key, key, "{}", "GET", url, new Dictionary<string, string> { ["Authorization"] = $"Bearer {{{{secret.{secret}}}}}" }, ToolTier.Read);

    private static PipelineDefinition Definition()
    {
        var parsed = PipelineDefinitionLoader.Parse(Pipeline);
        Assert.Empty(parsed.Errors);
        return parsed.Definition!;
    }

    private static readonly Dictionary<string, UserPackTool> Tools = new(StringComparer.Ordinal) { ["search"] = Search, ["unused"] = Unused };

    [Fact]
    public void FR524_only_secrets_of_tools_an_agent_is_offered_and_data_sources_a_stage_runs_are_reachable() =>
        Assert.Equal(["DATA_KEY", "SEARCH_KEY"], AppRunSecretRules.Reachable(Definition(), Tools, [Market]));

    [Fact]
    public void FR524_S4_122_a_consumer_secret_not_set_refuses_the_start_with_its_name()
    {
        UserPackSecret[] declared = [new("SEARCH_KEY", null, UserPackSecretProvider.Consumer), new("DATA_KEY", null, UserPackSecretProvider.Either)];
        var versionSecrets = PackListingDetail.Secrets([Search, Unused], [Market], declared);
        var uses = AppRunSecretRules.Uses(AppRunSecretRules.Reachable(Definition(), Tools, [Market]), versionSecrets, new Dictionary<string, IReadOnlyList<string>>());

        var refusal = AppRunSecretRules.Refusal(ConsumerSecretRules.Required(SecretRunContext.AppWorkspace, uses));

        Assert.Equal(ErrorCodes.SecretRequired, refusal!.Code);
        Assert.Equal(["SEARCH_KEY"], refusal.Details);
    }

    [Fact]
    public void FR524_S4_122_a_value_confirmed_for_every_host_the_version_sends_it_to_starts()
    {
        UserPackSecret[] declared = [new("SEARCH_KEY", null, UserPackSecretProvider.Consumer)];
        var versionSecrets = PackListingDetail.Secrets([Search], [Market], declared);
        var confirmed = new Dictionary<string, IReadOnlyList<string>> { ["SEARCH_KEY"] = ["api.acme.test"] };

        var uses = AppRunSecretRules.Uses(["SEARCH_KEY"], versionSecrets, confirmed);

        Assert.Equal(["api.acme.test"], Assert.Single(uses).Hosts);
        Assert.Null(AppRunSecretRules.Refusal(ConsumerSecretRules.Required(SecretRunContext.AppWorkspace, uses)));
    }

    [Fact]
    public void FR524_S4_122_a_value_confirmed_for_fewer_hosts_than_the_version_uses_is_refused()
    {
        var other = Tool("other", "https://hooks.acme.test/x", "SEARCH_KEY");
        UserPackSecret[] declared = [new("SEARCH_KEY", null, UserPackSecretProvider.Either)];
        var versionSecrets = PackListingDetail.Secrets([Search, other], [], declared);
        var confirmed = new Dictionary<string, IReadOnlyList<string>> { ["SEARCH_KEY"] = ["api.acme.test"] };

        var uses = AppRunSecretRules.Uses(["SEARCH_KEY"], versionSecrets, confirmed);

        Assert.Equal(["SEARCH_KEY"], ConsumerSecretRules.Required(SecretRunContext.AppWorkspace, uses));
    }

    [Fact]
    public void FR524_an_undeclared_secret_is_the_publishers_and_never_refuses()
    {
        var uses = AppRunSecretRules.Uses(["DATA_KEY"], PackListingDetail.Secrets([], [Market], []), new Dictionary<string, IReadOnlyList<string>>());

        Assert.Equal(UserPackSecretProvider.Publisher, Assert.Single(uses).ProvidedBy);
        Assert.Empty(ConsumerSecretRules.Required(SecretRunContext.AppWorkspace, uses));
    }

    [Fact]
    public void FR524_no_missing_secret_is_no_refusal() =>
        Assert.Null(AppRunSecretRules.Refusal([]));
}
