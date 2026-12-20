using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Packs.Careers;
using Tevrin.Packs.Coach;
using Tevrin.Packs.Forecasting;
using Tevrin.Packs.Markets;
using Tevrin.Packs.Studio;

namespace Tevrin.Engine.Tests.Pipelines;

/// <summary>
/// FR-509 (1.0.0, §3.8): declared inputs are new definition fields, left out of the canonical JSON when unused, so no
/// existing definition's hash changes. Every official pack definition's hash is pinned here as it was before M93.
/// </summary>
public class DeclaredInputsHashTests
{
    /// <summary>Every official definition (pack id, definition name) with its hash before declared inputs.</summary>
    public static TheoryData<string, string, string> OfficialHashes => new()
    {
        { "sdlc", "sdlc.pipeline.yaml", AgentBindingHashTests.SdlcHash },
        // 1.0.0 M97 (FR-509, FR-518): changed on purpose. Version 2 declares the Velocity guard's inputs (the coach row of
        // §4.121 stays compiled and reads its inputs through FR-509), so this is the one official definition whose canonical
        // JSON has "inputs". Runs pinned to the 0.9.0 hash 35c38caf… still run: their entry declares none, so the guard reads
        // the host's IVelocityInputsSource (VelocityDeclaredInputsTests).
        { "coach", "impulse-coach.pipeline.yaml", GateDescriptionTests.CoachHash },
        // 1.0.0 M96 (FR-518): changed on purpose, not by declared inputs: version 2 names the careers rules (and declares no
        // inputs: the rules declare their own). Runs pinned to the 0.9.0 hash 24c9d20b… resolve through the aliases (FR-519).
        { "careers", "job-application.pipeline.yaml", GateDescriptionTests.JobApplicationHash },
        // 1.1.0 M130 (FR-621): changed on purpose: version 2 computes the stats with the digest-stats rule; runs pinned to
        // 10abccfb… resolve through the alias (FR-627).
        { "careers", "job-digest.pipeline.yaml", GateDescriptionTests.JobDigestHash },
        // 1.0.0 M96 (FR-518): changed on purpose, not by declared inputs: version 2 names the brief-limits rule (which
        // declares its own inputs). Runs pinned to the 0.9.0 hash 924480f4… resolve through the alias (FR-519,
        // StudioAliasTests). 1.1.0 M130 (FR-621): changed on purpose again: version 3 names the rules that replaced the rest
        // of the studio guards and the render; runs pinned to bc3244d5… resolve through the aliases (FR-627).
        { "studio", "content-studio.pipeline.yaml", "80df7602f6ce644fd063b865dcb31d54d3d79f445a07255bb1ad7a2f507e1e88" },
        // 1.0.0 M97 (FR-518): changed on purpose, not by declared inputs: version 2 names the market-open, combine and
        // spread rules (which declare their own inputs). Runs pinned to the 0.9.0 hash 7a4ed9e7… resolve through the aliases
        // (FR-519, ForecastingAliasTests).
        { "forecasting", "forecast.pipeline.yaml", "5b77145cfd3c7c1836722327f7b07e38ff0ab27aa18ebcb62bf20d2f92e9318e" },
        { "forecasting", "forecast-calibration.pipeline.yaml", "6dbc16cfaa8e0a68a3522696b408b0fffb4f175e0588649ebe3e8764d81bcbd0" },
        // 1.0.0 M97 (FR-518): changed on purpose, not by declared inputs: version 2 names the universe and record rules
        // (which declare their own inputs). Runs pinned to the 0.9.0 hash 38199de2… resolve through the aliases (FR-519,
        // MarketsAliasTests).
        { "markets", "market-research.pipeline.yaml", "5b359fa6244def9473c9257bc370021b49cd1d7bdb976090fe2dd68547273a10" },
    };

    [Theory]
    [MemberData(nameof(OfficialHashes))]
    public void FR509_official_definition_hashes_are_unchanged(string packId, string name, string hash)
    {
        var source = Sources().Single(s => s.PackId == packId && s.Name == name);
        var parsed = PipelineDefinitionLoader.Parse(source.Yaml);
        Assert.Empty(parsed.Errors);
        Assert.Equal(hash, DefinitionHash.Compute(parsed.Definition!));
        if (packId != CoachPack.PackId)
        {
            Assert.DoesNotContain("\"inputs\":{", DefinitionHash.CanonicalJson(parsed.Definition!), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void FR509_every_official_definition_is_pinned()
    {
        var pinned = OfficialHashes.Select(row => (row.Data.Item1, row.Data.Item2)).ToHashSet();
        Assert.All(Sources(), s => Assert.Contains((s.PackId, s.Name), pinned));
    }

    private static IEnumerable<PackDefinitionSource> Sources()
    {
        IPipelinePack[] packs = [new SdlcPack(), new CoachPack(), new CareersPack(), new StudioPack(), new ForecastingPack(), new MarketsPack()];
        foreach (var pack in packs)
        {
            var registration = new PackRegistration(pack.Id);
            pack.Register(registration);
            foreach (var source in registration.Definitions)
            {
                yield return source;
            }
        }
    }
}
