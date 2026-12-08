using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.UnitTests.Publishing;

/// <summary>FR-480, FR-481, FR-484, FR-522 (1.0.0, M101): listing limits, the derived detail, withdrawals, which version a
/// run may pin, who may provide a secret and the official packs.</summary>
public class PackListingRulesTests
{
    private const string Pipeline = """
        pipeline: lookup
        version: 1
        title: Lookup
        trigger: { kind: manual }
        approval_modes: [strict, advisory]
        default_approval_mode: advisory
        start: [draft]
        artifacts:
          brief: { title: Brief, format: json, schema: brief.schema.json, approval: auto_lock, cascade: downstream, input: true }
          draft: { title: Draft, format: markdown, approval: auto_lock, cascade: downstream }
        statuses:
          drafting:  { generic: active }
          approving: { generic: active }
          done:      { generic: completed }
        stages:
          - id: draft
            title: Draft
            status: drafting
            agent: { key: drafter, prompt: lookup.draft }
            inputs: [brief]
            output: draft
          - id: approve
            title: Approve
            status: approving
            gate: { type: publish_approval, modes: [strict, advisory] }
        """;

    [Fact]
    public void FR480_a_listing_within_the_limits_is_normalised()
    {
        var text = PackListingRules.Validate(" Looks things up ", " # Lookup ", ["Search", "search", " data "], requestsWithdrawn: false);

        Assert.True(text.IsSuccess);
        Assert.Equal("Looks things up", text.Value.Summary);
        Assert.Equal("# Lookup", text.Value.Description);
        Assert.Equal(["search", "data"], text.Value.Tags);
    }

    [Fact]
    public void FR480_every_limit_breach_is_reported_in_one_VALIDATION()
    {
        var text = PackListingRules.Validate(
            new string('s', 161), new string('d', 10_001), ["a", "b", "c", "d", "e", "f"], requestsWithdrawn: true);

        Assert.Equal(EngineErrorCodes.Validation, text.Error!.Code);
        Assert.Contains(text.Error.Details, d => d.StartsWith("summary:", StringComparison.Ordinal));
        Assert.Contains(text.Error.Details, d => d.StartsWith("description:", StringComparison.Ordinal));
        Assert.Contains(text.Error.Details, d => d.StartsWith("tags:", StringComparison.Ordinal));
        Assert.Contains(text.Error.Details, d => d.StartsWith("status:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("two\nlines")]
    [InlineData("nul\0")]
    public void FR480_a_summary_is_one_line_of_text(string summary) =>
        Assert.True(PackListingRules.Validate(summary, null, null, requestsWithdrawn: false).IsFailure);

    [Theory]
    [InlineData("-lead")]
    [InlineData("has space")]
    [InlineData("under_score")]
    [InlineData("")]
    [InlineData("abcdefghijklmnopqrstuvwxyz12345")]
    public void FR480_a_tag_is_1_to_30_lower_case_letters_digits_and_hyphens(string tag) =>
        Assert.True(PackListingRules.Validate("ok", null, [tag], requestsWithdrawn: false).IsFailure);

    [Fact]
    public void FR480_the_detail_is_derived_from_the_published_version_worked_example_sends_data_to_api_acme_test()
    {
        var parsed = PipelineDefinitionLoader.Parse(Pipeline);
        Assert.Empty(parsed.Errors);
        var tool = new UserPackTool(
            "search", "Search", "Searches", "{}", "GET", "https://api.acme.test/search",
            new Dictionary<string, string> { ["Authorization"] = "Bearer {{secret.ACME_KEY}}" }, ToolTier.Read);
        var schemas = new Dictionary<string, string> { ["brief.schema.json"] = """{"type":"object"}""" };

        var detail = PackListingDetail.Build(
            "acme", [parsed.Definition!], schemas, [tool], [], [new UserPackSecret("ACME_KEY", "Your Acme key", UserPackSecretProvider.Consumer)]);

        Assert.Equal("pack:acme", detail.Scope);
        Assert.Equal(["api.acme.test"], detail.Hosts);
        Assert.Equal("Sends data to: api.acme.test", detail.SendsDataTo);
        var pipeline = Assert.Single(detail.Pipelines);
        Assert.Equal("acme.lookup", pipeline.Id);
        Assert.Equal(new ListingInput("brief", "Brief", ArtifactFormat.Json, """{"type":"object"}"""), Assert.Single(pipeline.Inputs));
        Assert.Equal("approve", Assert.Single(pipeline.Gates).Stage);
        var secret = Assert.Single(detail.Secrets);
        Assert.Equal(("ACME_KEY", "Your Acme key", UserPackSecretProvider.Consumer), (secret.Name, secret.Description, secret.ProvidedBy));
        Assert.Equal(["api.acme.test"], secret.Hosts);
    }

    [Fact]
    public void FR480_a_pack_that_calls_no_host_has_no_disclosure_and_an_undeclared_secret_is_the_publishers()
    {
        var tool = new UserPackTool("t", "T", "T", "{}", "GET", "https://b.example/x", new Dictionary<string, string> { ["X"] = "{{secret.K}}" }, ToolTier.Read);

        Assert.Null(PackListingDetail.Build("acme", [], new Dictionary<string, string>(), [], [], []).SendsDataTo);
        var detail = PackListingDetail.Build("acme", [], new Dictionary<string, string>(), [tool], [], []);
        Assert.Equal(UserPackSecretProvider.Publisher, Assert.Single(detail.Secrets).ProvidedBy);
        Assert.Equal("Sends data to: b.example", PackListingDetail.Disclosure(["b.example"]));
    }

    [Fact]
    public void FR481_withdraw_and_restore_follow_the_listing_status()
    {
        Assert.Equal(EngineErrorCodes.Conflict, PackListingRules.CheckWithdraw(exists: false, isWithdrawn: false)?.Code);
        Assert.Equal(EngineErrorCodes.Conflict, PackListingRules.CheckWithdraw(exists: true, isWithdrawn: true)?.Code);
        Assert.Null(PackListingRules.CheckWithdraw(exists: true, isWithdrawn: false));
        Assert.Equal(EngineErrorCodes.Conflict, PackListingRules.CheckRestore(isWithdrawn: false)?.Code);
        Assert.Null(PackListingRules.CheckRestore(isWithdrawn: true));
        Assert.Equal(EngineErrorCodes.Conflict, PackListingRules.CheckEditable(isWithdrawn: true)?.Code);
        Assert.Equal(EngineErrorCodes.Conflict, PackListingRules.CheckWithdrawVersion("1.0.0", isWithdrawn: true)?.Code);
        Assert.Null(PackListingRules.CheckWithdrawVersion("1.0.0", isWithdrawn: false));
    }

    [Fact]
    public void FR481_a_run_pins_the_requested_or_latest_available_version()
    {
        PackVersionCandidate[] versions = [new("1.0.0", false), new("1.2.0", true), new("1.1.0", false)];

        Assert.Equal("1.1.0", PackVersionAvailability.Choose(false, versions, null).Value);
        Assert.Equal("1.0.0", PackVersionAvailability.Choose(false, versions, "1.0.0").Value);
    }

    [Theory]
    [InlineData(false, "1.2.0")]
    [InlineData(false, "9.9.9")]
    [InlineData(false, "latest")]
    [InlineData(true, null)]
    [InlineData(true, "1.0.0")]
    public void FR481_a_withdrawn_pack_or_version_is_PACK_VERSION_UNAVAILABLE(bool packWithdrawn, string? requested)
    {
        PackVersionCandidate[] versions = [new("1.0.0", false), new("1.2.0", true)];

        var chosen = PackVersionAvailability.Choose(packWithdrawn, versions, requested);

        Assert.Equal(EngineErrorCodes.PackVersionUnavailable, chosen.Error!.Code);
    }

    [Fact]
    public void FR481_a_pack_with_every_version_withdrawn_is_PACK_VERSION_UNAVAILABLE() =>
        Assert.Equal(
            EngineErrorCodes.PackVersionUnavailable,
            PackVersionAvailability.Choose(false, [new PackVersionCandidate("1.0.0", true)], null).Error!.Code);

    [Fact]
    public void FR522_a_data_source_base_secret_must_stay_the_publishers()
    {
        UserPackRule[] rules =
        [
            new("acme-data", UserPackRuleType.Fetch, "Acme", """{ "base": "secret(\"ACME_BASE\")", "requests": [{ "name": "a", "path": "/a" }] }"""),
            new("plain", UserPackRuleType.Fetch, "Plain", """{ "base": "https://api.acme.test", "requests": [] }"""),
            new("broken", UserPackRuleType.Fetch, "Broken", "not json"),
        ];

        var refused = PackSecretProviderRules.Check("ACME_BASE", UserPackSecretProvider.Consumer, rules);

        Assert.Equal(EngineErrorCodes.Conflict, refused?.Code);
        Assert.Equal("providedBy", refused!.Field);
        Assert.Equal(["acme-data"], refused.Details);
        Assert.NotNull(PackSecretProviderRules.Check("ACME_BASE", UserPackSecretProvider.Either, rules));
        Assert.Null(PackSecretProviderRules.Check("ACME_BASE", UserPackSecretProvider.Publisher, rules));
        Assert.Null(PackSecretProviderRules.Check("ACME_KEY", UserPackSecretProvider.Consumer, rules));
    }

    [Fact]
    public void FR484_the_five_official_packs_are_listed_by_Tevrin_with_their_fixed_ids()
    {
        Assert.Equal(["coach", "careers", "studio", "forecasting", "markets"], OfficialPackListings.All.Select(p => p.Slug));
        Assert.Equal(Guid.Parse("0193c0de-0001-7000-8000-000000000001"), OfficialPackListings.Find("coach")!.PackId);
        Assert.Equal(5, OfficialPackListings.All.Select(p => p.PackId).Distinct().Count());
        Assert.All(OfficialPackListings.All, p => Assert.InRange(p.Summary.Length, 1, PackListingRules.SummaryMaxLength));
        Assert.All(OfficialPackListings.All, p => Assert.True(PackListingRules.Validate(p.Summary, null, [.. p.Tags], false).IsSuccess));
        Assert.Equal("Tevrin", OfficialPackListings.Publisher);
        Assert.Null(OfficialPackListings.Find("acme"));
    }
}
