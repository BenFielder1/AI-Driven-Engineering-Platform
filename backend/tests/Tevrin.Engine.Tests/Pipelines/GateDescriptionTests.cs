using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Packs.Careers;
using Tevrin.Packs.Coach;
using static Tevrin.Engine.Tests.Pipelines.DefinitionYaml;

namespace Tevrin.Engine.Tests.Pipelines;

/// <summary>
/// FR-405, §7 (0.9.0, M79b): a gate's optional <c>description</c> is the copy the gate inbox shows. It loads, is capped at
/// <see cref="StageGate.DescriptionMaxLength"/> characters (<c>DEF_PARSE</c>), and is left out of the canonical JSON when
/// unused, so every existing definition keeps its hash (pinned below as they were before M79b).
/// </summary>
public class GateDescriptionTests
{
    /// <summary>1.0.0 M97 (FR-509, FR-518): changed on purpose. <c>impulse-coach</c> version 2 declares the Velocity guard's
    /// inputs (§4.121: it stays compiled and reads them through FR-509); the 0.9.0 hash (<c>35c38caf…</c>) still resolves
    /// from the stored definitions (<c>VelocityDeclaredInputsTests</c>). The description itself still changes no hash.</summary>
    public const string CoachHash = "3c8a1555e2e5dc14043e729cfae7e656ed86505b53a8c65593416aa40b6e6794";
    /// <summary>1.0.0 M96 (FR-518): changed on purpose. <c>job-application</c> version 2 names the careers rules that replaced
    /// four guards and handlers (fit-evidence stays a compiled guard, D-1.0.0-58), so it has a new hash; the 0.9.0 hash
    /// (<c>24c9d20b…</c>) still resolves from the stored definitions through the aliases (FR-519, <c>CareersAliasTests</c>).
    /// The description itself still changes no hash. 1.1.0 M130 (FR-621): changed on purpose again. Version 3 names the
    /// rules that replaced the rest of the careers guards and handlers; the 1.0.0 hashes (<c>91ccd9a8…</c>, and
    /// <c>10abccfb…</c> for <c>job-digest</c>, now version 2) still resolve through the aliases (FR-627, <c>CareersAliasTests</c>).</summary>
    public const string JobApplicationHash = "3b26a130564eec490883a01495304a3ae3d63e1c0507d33a69d024623610c024";
    public const string JobDigestHash = "11e37676b6164264cf0802270398aaf3984aa3652054b2f27399258e37284783";

    private const string GateLine = "gate: { type: report_approval, modes: [strict], approves: report }";

    private static string WithDescription(string description) =>
        Edit(GateLine, $"gate: {{ type: report_approval, modes: [strict], approves: report, description: \"{description}\" }}");

    private static string Read(Stream stream)
    {
        using (stream)
        using (var reader = new StreamReader(stream))
        {
            return reader.ReadToEnd();
        }
    }

    private static string Hash(string yaml) => DefinitionHash.Compute(PipelineDefinitionLoader.Parse(yaml).Definition!);

    [Fact]
    public void FR405_a_gate_description_loads_and_validates()
    {
        var result = PipelineDefinitionLoader.ParseAndValidate(WithDescription("Tevrin publishes nothing."), Catalog);

        Assert.Empty(result.Errors);
        var gate = result.Definition!.Stages.Single(s => s.Id == "summarise").Gate!;
        Assert.Equal("Tevrin publishes nothing.", gate.Description);
    }

    [Fact]
    public void FR405_a_gate_without_a_description_has_none() =>
        Assert.Null(PipelineDefinitionLoader.Parse(Minimal).Definition!.Stages.Single(s => s.Id == "summarise").Gate!.Description);

    [Fact]
    public void FR405_a_description_at_the_cap_is_accepted() =>
        Assert.Empty(Errors(WithDescription(new string('a', StageGate.DescriptionMaxLength))));

    [Fact]
    public void FR405_a_description_over_the_cap_is_refused() =>
        Assert.Equal(
            [(DefinitionErrorCodes.Parse, "stages[2].gate.description")],
            Errors(WithDescription(new string('a', StageGate.DescriptionMaxLength + 1))));

    [Fact]
    public void FR405_a_blank_description_is_refused() =>
        Assert.Equal([(DefinitionErrorCodes.Parse, "stages[2].gate.description")], Errors(WithDescription("  ")));

    [Fact]
    public void FR405_a_description_is_hashed_and_reads_back_to_the_same_hash()
    {
        var definition = PipelineDefinitionLoader.Parse(WithDescription("Paper decision: nothing is traded.")).Definition!;
        var json = DefinitionHash.CanonicalJson(definition);

        Assert.Contains("\"description\":\"Paper decision: nothing is traded.\"", json, StringComparison.Ordinal);
        Assert.Equal(json, DefinitionHash.CanonicalJson(PipelineDefinitionLoader.Parse(json).Definition!));
        Assert.NotEqual(AgentBindingHashTests.MinimalHash, DefinitionHash.Compute(definition));
    }

    [Fact]
    public void FR405_canonical_json_omits_an_unused_description()
    {
        Assert.DoesNotContain("\"description\"", DefinitionHash.CanonicalJson(PipelineDefinitionLoader.Parse(Minimal).Definition!), StringComparison.Ordinal);
        Assert.Equal(AgentBindingHashTests.MinimalHash, Hash(Minimal));
    }

    [Fact]
    public void FR405_the_sdlc_coach_and_careers_hashes_are_unchanged()
    {
        Assert.Equal(AgentBindingHashTests.SdlcHash, Hash(Read(SdlcPack.OpenDefinition())));
        Assert.Equal(CoachHash, Hash(Read(CoachPack.OpenDefinition())));
        Assert.Equal(JobApplicationHash, Hash(Read(CareersPack.OpenDefinition(CareersPack.ApplicationDefinitionName))));
        Assert.Equal(JobDigestHash, Hash(Read(CareersPack.OpenDefinition(CareersPack.DigestDefinitionName))));
    }

    [Theory]
    [InlineData("fixture-review.pipeline.yaml", AgentBindingHashTests.FixtureReviewHash)]
    [InlineData("sdlc-sketch.pipeline.yaml", AgentBindingHashTests.SdlcSketchHash)]
    [InlineData("fixture-editorial.pipeline.yaml", EngineAdditionsHashTests.EditorialHash)]
    [InlineData("fixture-veto.pipeline.yaml", EngineAdditionsHashTests.VetoHash)]
    [InlineData("fixture-variants.pipeline.yaml", EngineAdditionsHashTests.VariantsHash)]
    [InlineData("fixture-outcomes.pipeline.yaml", EngineAdditionsHashTests.OutcomesHash)]
    [InlineData("fixture-forecast.pipeline.yaml", EngineAdditionsHashTests.ForecastHash)]
    [InlineData("fixture-postmortem.pipeline.yaml", EngineAdditionsHashTests.PostmortemHash)]
    public void FR405_the_engine_fixture_hashes_are_unchanged(string fixture, string hash) =>
        Assert.Equal(hash, DefinitionHash.Compute(Fixtures.Load(fixture)));
}
