using System.Text.Json.Nodes;
using S = Tevrin.IntegrationTests.Pipelines.StudioFlowSamples;

namespace Tevrin.Packs.Studio.Tests;

/// <summary>FR-404, §4.91 P2: <c>studio.package-rules</c> quotes an unsupported number exactly as written (thousands
/// separators and trailing zeros kept).</summary>
public class PackageRulesNumberTextTests
{
    [Fact]
    public void FR404_P2_quotes_a_number_with_a_thousands_separator_or_trailing_zero_as_written()
    {
        var json = JsonNode.Parse(S.Package("Savers lost £1,200 a year to inflation"))!;
        json["description"] = "Inflation was 2.50% at the peak.";

        Assert.Equal(
            [
                "P2: title states \"1,200\", which isn't in its facts (f1)",
                "P2: description states \"2.50\", which isn't in its facts (f1)",
            ],
            PackageRules.Check(Package.Read(json.ToJsonString()), ResearchNotes.Read(S.Notes), ChannelProfile.Read(S.ChannelProfile)));
    }
}
