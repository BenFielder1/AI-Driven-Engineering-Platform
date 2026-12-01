using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Tests.Pipelines;

/// <summary>
/// FR-393, FR-394, FR-397 (0.9.0, M78): the engine additions leave every existing definition's hash unchanged. The hashes of
/// the fixtures that use the constructs they extend (routes, vetoes, follow-ups, <c>writes_feedback</c>, handler outputs)
/// are pinned here as they were before M78, as <see cref="AgentBindingHashTests"/> pins the SDLC's.
/// </summary>
public class EngineAdditionsHashTests
{
    public const string EditorialHash = "f5593a0f0302f7d085f1ce6066bfb1ce27700fc0c37c181ad114c45d537a84d7";
    public const string VetoHash = "38e278407ca43d80e0f80ada173b5587ba1771ed8ac6bc29aa3e11e99c8bef92";
    public const string PostmortemHash = "785096b6001dedfd87354b48680b352e03b3812b47c60c560c7afc852a695044";
    public const string HandlerOutputHash = "33e425ea16194cad481c2e2e646440ed1b68ca99e31d98bd937740966e7a80f8";
    public const string OutcomesHash = "f972a765faa66d9bd912fa5900101726e3f25992f9bb447be66d9e26d0f20f8a";
    public const string ForecastHash = "128f0bc9024bc34c9858592f293ea64a39906dc28c31128ae6726c84cffb9cc8";
    public const string VariantsHash = "1a3408fee51a1d1ce5357acae7e043da991595e1d68a27f4cc1ada7cca5d24fc";
    public const string RecheckHash = "3b29359a8d40adb2609855917710b79d77314b9feac87278d3050fb828991c61";

    [Theory]
    [InlineData("fixture-editorial.pipeline.yaml", EditorialHash)]
    [InlineData("fixture-veto.pipeline.yaml", VetoHash)]
    [InlineData("fixture-postmortem.pipeline.yaml", PostmortemHash)]
    [InlineData("fixture-handler-output.pipeline.yaml", HandlerOutputHash)]
    [InlineData("fixture-outcomes.pipeline.yaml", OutcomesHash)]
    public void FR393_FR394_FR397_existing_fixture_hashes_are_unchanged(string fixture, string hash) =>
        Assert.Equal(hash, DefinitionHash.Compute(Fixtures.Load(fixture)));

    /// <summary>FR-395, FR-396 (M78): the fixtures whose stages became outcome targets (fan-out, variants, handler) and the
    /// one whose handler follow-up records outcomes keep their hashes.</summary>
    [Theory]
    [InlineData("fixture-forecast.pipeline.yaml", ForecastHash)]
    [InlineData("fixture-variants.pipeline.yaml", VariantsHash)]
    [InlineData("fixture-recheck.pipeline.yaml", RecheckHash)]
    [InlineData("fixture-outcomes.pipeline.yaml", OutcomesHash)]
    public void FR395_FR396_existing_fixture_hashes_are_unchanged(string fixture, string hash) =>
        Assert.Equal(hash, DefinitionHash.Compute(Fixtures.Load(fixture)));
}
