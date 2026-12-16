using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Tevrin.Api.Auth;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Domain.Deployments;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Notifications;
using Tevrin.Engine.Runtime.Persistence;
using Tevrin.Infrastructure.Databases;
using Tevrin.Infrastructure.Deployments;
using Tevrin.Infrastructure.Persistence.Conversion;
using Tevrin.Platform.Json;

namespace Tevrin.UnitTests.Common;

/// <summary>
/// §4.85 (amends §4.77, FR-325, FR-326): FR-368, the transient and wire <c>aide</c> names 0.8.x still read are refused
/// from 0.9.0; FR-369, the names held in data Tevrin can't rewrite are read for good.
/// </summary>
public sealed class Fr368RetiredNameTests
{
    // ---------- FR-368: tokens ----------

    [Fact]
    public void FR368_New_tokens_start_tevrin_pat_and_are_well_formed()
    {
        Assert.StartsWith("tevrin_pat_", ApiTokenRules.Format(new byte[32]), StringComparison.Ordinal);
        Assert.True(ApiTokenRules.IsWellFormed(ApiTokenRules.Format(new byte[32])));
    }

    [Fact]
    public void FR368_A_0_7_0_aide_pat_token_is_not_well_formed() =>
        Assert.False(ApiTokenRules.IsWellFormed("aide_pat_" + new string('A', 43)));

    // ---------- FR-368: cookies, OAuth state items, the token claim ----------

    [Fact]
    public void FR368_Cookies_and_the_token_claim_have_tevrin_names_only()
    {
        Assert.Equal(
            ["tevrin.auth", "tevrin.external", "tevrin.af"],
            [AuthConstants.AuthCookieName, AuthConstants.ExternalCookieName, AuthConstants.AntiforgeryCookieName]);
        Assert.Equal("tevrin:token_id", AuthConstants.TokenIdClaim);
        Assert.DoesNotContain(
            typeof(AuthConstants).GetFields(),
            f => f.IsLiteral && f.GetRawConstantValue() is string value && value.StartsWith("aide", StringComparison.Ordinal));
    }

    [Fact]
    public void FR368_An_OAuth_state_item_under_its_pre_0_8_0_name_is_not_read()
    {
        var properties = new AuthenticationProperties();
        properties.Items["aide.mode"] = GitHubAuth.ConnectMode;

        Assert.False(GitHubAuth.TryGetItem(properties, GitHubAuth.ModeItem, out var mode));
        Assert.Null(mode);
    }

    [Fact]
    public void FR368_An_OAuth_state_item_under_its_tevrin_name_is_read()
    {
        var properties = new AuthenticationProperties();
        properties.Items["tevrin.mode"] = GitHubAuth.ConnectMode;

        Assert.True(GitHubAuth.TryGetItem(properties, GitHubAuth.ModeItem, out var mode));
        Assert.Equal(GitHubAuth.ConnectMode, mode);
        Assert.Equal(
            ["tevrin.mode", "tevrin.link_user", "tevrin.github_app"],
            [GitHubAuth.ModeItem, GitHubAuth.LinkUserItem, GitHubAuth.AppClientItem]);
    }

    // ---------- FR-368: approval links ----------

    private const string SigningKey = "fr368-signing-key-0123456789abcdefghij";

    [Fact]
    public void FR368_A_link_signed_with_the_pre_0_8_0_purpose_fails_verification()
    {
        var linkId = Guid.CreateVersion7();
        // What a pre-0.8.0 link's nonce was: the MAC under the old purpose, stored as its hash.
        var oldNonce = System.Security.Cryptography.HMACSHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(SigningKey),
            System.Text.Encoding.UTF8.GetBytes("aide-approval-link/v1:" + linkId.ToString("N")));

        Assert.False(ApprovalTokens.Verify(SigningKey, linkId, oldNonce, ApprovalTokens.NonceHash(oldNonce)));
    }

    [Fact]
    public void FR368_A_link_signed_with_the_tevrin_purpose_verifies()
    {
        var linkId = Guid.CreateVersion7();
        var nonce = ApprovalTokens.Nonce(SigningKey, linkId);

        Assert.Equal("tevrin-approval-link/v1:", ApprovalTokens.Purpose);
        Assert.True(ApprovalTokens.Verify(SigningKey, linkId, nonce, ApprovalTokens.NonceHash(nonce)));
    }

    // ---------- FR-368: the step trailer is written as Tevrin-Step-Id only; FR-369: AIDE-Step-Id is still matched ----------

    [Fact]
    public void FR368_A_step_commit_carries_only_the_Tevrin_Step_Id_trailer()
    {
        var stepId = Guid.CreateVersion7();

        var message = CodeGeneration.CommitMessage(1, "Add the API", ["src/api.ts"], stepId);

        Assert.Contains($"Tevrin-Step-Id: {stepId:D}", message.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("AIDE-Step-Id", message.Body, StringComparison.Ordinal);
    }

    [Fact]
    public void FR369_A_step_commit_is_found_by_either_trailer()
    {
        var stepId = Guid.CreateVersion7();

        Assert.Equal([$"Tevrin-Step-Id: {stepId:D}", $"AIDE-Step-Id: {stepId:D}"], CodeGeneration.StepTrailerLines(stepId));
    }

    // ---------- FR-368: Fake failure markers ----------

    [Fact]
    public void FR368_The_pre_0_8_0_Fake_failure_markers_are_ignored()
    {
        Assert.False(FakeDeploymentRules.FailsBuild([".aide-fake/fail-build"]));
        Assert.False(FakeDeploymentRules.FailsMigration([".aide-fake/fail-migration"]));
        Assert.False(FakeDeploymentRules.NamesFailMigrationMarker("the commit contains .aide-fake/fail-migration"));
        Assert.DoesNotContain("aide-fake:fail", FakeAwareMigrationSqlExecutor.FailMarkers);
    }

    [Fact]
    public void FR368_The_Tevrin_Fake_failure_markers_still_fail()
    {
        Assert.True(FakeDeploymentRules.FailsBuild([".tevrin-fake/fail-build"]));
        Assert.True(FakeDeploymentRules.FailsMigration([".tevrin-fake/fail-migration"]));
        Assert.Equal(["tevrin-fake:fail"], FakeAwareMigrationSqlExecutor.FailMarkers);
    }

    // ---------- plans (FR-369) ----------

    private const string PlanReply = """
        {"steps": [
          {"number": 1, "title": "Skeleton", "task": "Create the app.", "files": [{"path": "src/app.ts", "action": "create"}], "dependencies": []},
          {"number": 2, "title": "API", "task": "Add routes.", "files": [{"path": "src/routes.ts", "action": "create"}], "dependencies": [1]}
        ]}
        """;

    private const string Fence = "```";

    private const string Lf = "\n";

    [Theory]
    [InlineData("aide-plan")]
    [InlineData("tevrin-plan")]
    public void FR369_A_stored_plan_block_parses_under_either_name(string language)
    {
        var steps = PlanDocument.ParseAgentOutput(PlanReply, 20).Value;
        var markdown = PlanDocument.Render(SdlcArtifacts.ImplementationPlan, steps)
            .Replace(Fence + PlanDocument.BlockLanguage + Lf, Fence + language + Lf, StringComparison.Ordinal);

        var parsed = PlanDocument.ParseMarkdown(markdown, 20);

        Assert.True(parsed.IsSuccess, parsed.Error?.Message);
        Assert.Equal(PlanDocument.ToJson(steps), PlanDocument.ToJson(parsed.Value));
    }

    [Fact]
    public void FR369_A_plan_with_a_tevrin_plan_and_an_aide_plan_block_is_INVALID_PLAN() =>
        Assert.Equal(
            ErrorCodes.InvalidPlan,
            PlanDocument.ParseMarkdown(
                Fence + "tevrin-plan" + Lf + "{}" + Lf + Fence + Lf + Lf + Fence + "aide-plan" + Lf + "{}" + Lf + Fence, null).Error!.Code);

    [Fact]
    public void FR369_Plan_block_names()
    {
        Assert.Equal(("tevrin-plan", "aide-plan"), (PlanDocument.TevrinBlockLanguage, PlanDocument.LegacyBlockLanguage));

        // New plans write tevrin-plan only.
        Assert.Equal(PlanDocument.TevrinBlockLanguage, PlanDocument.BlockLanguage);
    }

    // ---------- merge strategy: FR-368 refuses aide_merges as API input, FR-369 reads it in stored payloads ----------

    private static readonly JsonSerializerOptions ApiJson = new(JsonSerializerDefaults.Web) { Converters = { new DomainEnumJsonConverter() } };

    private sealed record StrategyBody(MergeStrategy? MergeStrategy);

    [Fact]
    public void FR368_The_merge_strategy_is_written_tevrin_merges_everywhere()
    {
        Assert.Equal("tevrin_merges", MergeStrategy.TevrinMerges.ToWire());
        Assert.Equal(["tevrin_merges", "manual", "fast_forward", "squash"], EnumStrings.Values<MergeStrategy>());
        Assert.Equal("\"tevrin_merges\"", JsonSerializer.Serialize(MergeStrategy.TevrinMerges, ApiJson));
        Assert.Equal("""{"mergeStrategy":"tevrin_merges"}""", JsonSerializer.Serialize(new StrategyBody(MergeStrategy.TevrinMerges), ApiJson));
        Assert.Equal("\"tevrin_merges\"", TevrinJson.Serialize(MergeStrategy.TevrinMerges));
        Assert.Equal("tevrin_merges", new EnumWireConverter<MergeStrategy>().ConvertToProvider(MergeStrategy.TevrinMerges));
    }

    [Fact]
    public void FR368_aide_merges_is_refused_as_API_input()
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<MergeStrategy>("\"aide_merges\"", ApiJson));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<StrategyBody>("""{"mergeStrategy":"aide_merges"}""", ApiJson));
    }

    [Theory]
    [InlineData("tevrin_merges", MergeStrategy.TevrinMerges)]
    [InlineData("manual", MergeStrategy.Manual)]
    [InlineData("fast_forward", MergeStrategy.FastForward)]
    [InlineData("squash", MergeStrategy.Squash)]
    public void FR368_The_API_reads_the_written_merge_strategy_names(string wire, MergeStrategy expected) =>
        Assert.Equal(expected, JsonSerializer.Deserialize<StrategyBody>($$"""{"mergeStrategy":"{{wire}}"}""", ApiJson)!.MergeStrategy);

    [Fact]
    public void FR369_aide_merges_in_a_stored_payload_still_reads_as_tevrin_merges()
    {
        Assert.Equal(MergeStrategy.TevrinMerges, EnumStrings.Parse<MergeStrategy>("aide_merges"));
        Assert.Equal(MergeStrategy.TevrinMerges, new EnumWireConverter<MergeStrategy>().ConvertFromProvider("aide_merges"));
        Assert.Equal(MergeStrategy.TevrinMerges, TevrinJson.Deserialize<MergeStrategy>("\"aide_merges\""));
        Assert.Equal(MergeStrategy.TevrinMerges, TevrinJson.Deserialize<StrategyBody>("""{"mergeStrategy":"aide_merges"}""").MergeStrategy);
    }

    [Theory]
    [InlineData("aide")]
    [InlineData("merges")]
    [InlineData("aide_merge")]
    [InlineData("")]
    public void FR368_An_unknown_merge_strategy_is_rejected(string wire)
    {
        var json = $"\"{wire}\"";

        Assert.False(EnumStrings.TryParse<MergeStrategy>(wire, out _));
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<MergeStrategy>(json, ApiJson));
        Assert.Throws<JsonException>(() => TevrinJson.Deserialize<MergeStrategy>(json));
    }

    [Fact]
    public void FR369_Only_renamed_enum_members_have_aliases()
    {
        Assert.Equal(KeyValuePair.Create("aide_merges", MergeStrategy.TevrinMerges), Assert.Single(EnumStrings.Aliases<MergeStrategy>()));
        Assert.Empty(EnumStrings.Aliases<GitProvider>());
    }

    // ---------- FR-369: system actor, platform names ----------

    [Fact]
    public void FR369_An_audit_record_by_aide_system_lists_as_the_system_actor()
    {
        Assert.True(SystemActor.IsSystemName("tevrin-system"));
        Assert.True(SystemActor.IsSystemName("aide-system"));
        Assert.True(SystemActor.IsSystemName(SystemActor.Name));
        Assert.False(SystemActor.IsSystemName("someone"));
        Assert.False(SystemActor.IsSystemName(null));
        Assert.Equal("tevrin-system", SystemActor.Name);
    }

    [Fact]
    public void FR369_A_pre_0_8_0_aide_preview_Railway_environment_is_still_found()
    {
        Assert.True(RailwayRules.IsPreviewEnvironment("aide-preview"));
        Assert.Equal("aide-preview", RailwayRules.FindPreviewEnvironment(["production", "aide-preview"], n => n));
        Assert.Equal("tevrin-preview", RailwayRules.FindPreviewEnvironment(["aide-preview", "tevrin-preview"], n => n));
    }

    [Theory]
    [InlineData("""{"tevrinDeploymentId":"new-id"}""", "new-id")]
    [InlineData("""{"aideDeploymentId":"old-id"}""", "old-id")]
    [InlineData("""{"tevrinDeploymentId":"new-id","aideDeploymentId":"old-id"}""", "new-id")]
    [InlineData("""{"other":"x"}""", null)]
    public void FR369_A_Vercel_deployment_made_before_0_8_0_is_found_by_its_old_meta_key(string meta, string? expected)
    {
        using var json = JsonDocument.Parse(meta);

        Assert.Equal(expected, VercelApiClient.MetaDeploymentId(json.RootElement));
    }

    [Fact]
    public void FR369_Netlify_builds_are_titled_tevrin_and_found_under_either_title()
    {
        var id = Guid.Parse("0194d6a2-0000-7000-8000-000000000001");
        Assert.Equal(["tevrin:" + id.ToString("D"), "aide:" + id.ToString("D")], NetlifyRules.BuildTitles(id));
        Assert.Equal("tevrin:hook:abc1234", NetlifyRules.HookDeployTitle("abc1234"));
        Assert.Equal(["tevrin:hook:abc1234", "aide:hook:abc1234"], NetlifyRules.HookDeployTitles("abc1234"));
        Assert.Equal("tevrin previews ", NetlifyRules.HookTitlePrefix);
        Assert.Equal("aide previews ", NetlifyRules.LegacyHookTitlePrefix);
    }
}
