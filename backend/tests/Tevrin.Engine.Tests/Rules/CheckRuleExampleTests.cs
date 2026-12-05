using static Tevrin.Engine.Tests.Rules.RuleTestHelpers;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>FR-512 acceptance (1.0.0 M94): §4.119's example rule and its three sample scripts give exactly the listed
/// findings, in that order.</summary>
public sealed class CheckRuleExampleTests
{
    private static IReadOnlyList<string> FindingsFor(string script) =>
        Findings(Rule(CitationsYaml), ("script", script), ("notes", Notes));

    [Fact]
    public void FR512_a_claim_citing_f1_with_its_numbers_has_no_findings()
    {
        Assert.Empty(FindingsFor("""{ "lines": [{ "kind": "claim", "text": "Revenue grew 12% in 2025", "factIds": ["f1"] }] }"""));
    }

    [Fact]
    public void FR512_the_second_sample_gives_S1_then_S2_then_S3_in_check_then_document_order()
    {
        var findings = FindingsFor("""
            { "lines": [
              { "kind": "claim", "text": "Revenue grew 15%", "factIds": ["f1", "f9"] },
              { "kind": "claim", "text": "It was a good year", "factIds": [] } ] }
            """);

        Assert.Equal(
            [
                "S1: lines[1] is a claim with no fact",
                "S2: lines[0] cites f9, which isn't in the research notes",
                "S3: lines[0] states 15, which its facts don't support",
            ],
            findings);
    }

    [Fact]
    public void FR512_an_opinion_citing_nothing_has_no_findings_because_S1_and_S3_apply_to_claims_only()
    {
        Assert.Empty(FindingsFor("""{ "lines": [{ "kind": "opinion", "text": "I think 99% agree", "factIds": [] }] }"""));
    }

    [Fact]
    public void FR512_the_example_rule_reads_its_key_type_and_inputs()
    {
        var rule = Rule(CitationsYaml);

        Assert.Equal("citations", rule.Key);
        Assert.Equal(["script", "notes"], rule.InputNames);
        Assert.Equal(["S1", "S2", "S3"], rule.Checks.Select(c => c.Id));
        Assert.Equal("lines", rule.Checks[0].ItemPath);
    }
}
