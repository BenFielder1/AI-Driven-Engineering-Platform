using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers.Tests;

/// <summary>FR-621 (1.1.0, §4.130): the careers checks fit the 1,000,000-step budget of a check rule, with headroom, at the
/// largest inputs a run plausibly has: a budget overrun would reject (or veto) a run 0.9.0 passed.</summary>
public class CareersBudgetTests
{
    private const int Headroom = FormulaLimits.MaxCheckRuleSteps / 2;

    private static readonly string PastedText = string.Join(" ", Enumerable.Repeat("We are hiring a platform engineer.", 120));

    private static readonly DateTimeOffset Start = new(2027, 1, 10, 9, 0, 0, TimeSpan.Zero);

    /// <summary>A master CV of 30 roles of 20 achievements each (with metrics), 60 skills, 10 education and 10
    /// certification entries and 5 summary sentences.</summary>
    private static string BigMaster() => new JsonObject
    {
        ["summary"] = new JsonArray([.. Enumerable.Range(0, 5).Select(i => (JsonNode)new JsonObject { ["id"] = $"sum-{i}", ["text"] = $"Engineer for {i + 8} years." })]),
        ["roles"] = new JsonArray([.. Enumerable.Range(0, 30).Select(r => (JsonNode)new JsonObject
        {
            ["id"] = $"r{r}", ["employer"] = $"Employer {r}", ["title"] = "Engineer", ["start"] = "2001-01", ["end"] = "2002-01",
            ["achievements"] = new JsonArray([.. Enumerable.Range(0, 20).Select(a => (JsonNode)new JsonObject
            {
                ["id"] = $"r{r}-a{a}", ["text"] = $"Cut costs by {a + 10}% for {r + 2} teams", ["skills"] = new JsonArray("C#", "SQL"), ["metrics"] = new JsonArray($"{a}.5% faster"),
            })]),
        })]),
        ["education"] = new JsonArray([.. Enumerable.Range(0, 10).Select(i => (JsonNode)new JsonObject { ["id"] = $"edu-{i}", ["institution"] = $"Uni {i}", ["qualification"] = "BSc", ["start"] = "1990-09", ["end"] = "1993-06" })]),
        ["certifications"] = new JsonArray([.. Enumerable.Range(0, 10).Select(i => (JsonNode)new JsonObject { ["id"] = $"cert-{i}", ["name"] = $"Cert {i}", ["issuer"] = "Issuer", ["date"] = "2020-01" })]),
        ["skills"] = new JsonArray([.. Enumerable.Range(0, 60).Select(i => (JsonNode)new JsonObject { ["id"] = $"skill-{i}", ["name"] = $"Skill {i}", ["years"] = 3 })]),
    }.ToJsonString();

    /// <summary>A tailored CV of 30 roles of 4 bullets (120), each citing 3 achievements, 30 skills, and every
    /// education and certification entry.</summary>
    private static string BigTailored() => new JsonObject
    {
        ["headline"] = "Engineer",
        ["summary"] = new JsonArray([.. Enumerable.Range(0, 5).Select(i => (JsonNode)new JsonObject { ["text"] = $"Engineer for {i + 8} years.", ["sources"] = new JsonArray($"sum-{i}") })]),
        ["experience"] = new JsonArray([.. Enumerable.Range(0, 30).Select(r => (JsonNode)new JsonObject
        {
            ["roleId"] = $"r{r}", ["employer"] = $"Employer {r}", ["title"] = "Engineer", ["start"] = "2001-01", ["end"] = "2002-01",
            ["bullets"] = new JsonArray([.. Enumerable.Range(0, 4).Select(b => (JsonNode)new JsonObject
            {
                ["text"] = $"Cut costs by {b + 10}% for {r + 2} teams",
                ["sources"] = new JsonArray($"r{r}-a{b}", $"r{r}-a{b + 1}", $"r{r}-a{b + 2}"),
            })]),
        })]),
        ["education"] = new JsonArray([.. Enumerable.Range(0, 10).Select(i => (JsonNode)new JsonObject { ["institution"] = $"Uni {i}", ["qualification"] = "BSc", ["start"] = "1990-09", ["end"] = "1993-06", ["sources"] = new JsonArray($"edu-{i}") })]),
        ["certifications"] = new JsonArray([.. Enumerable.Range(0, 10).Select(i => (JsonNode)new JsonObject { ["name"] = $"Cert {i}", ["issuer"] = "Issuer", ["date"] = "2020-01", ["sources"] = new JsonArray($"cert-{i}") })]),
        ["skills"] = new JsonArray([.. Enumerable.Range(0, 30).Select(i => (JsonNode)new JsonObject { ["name"] = $"Skill {i}", ["sources"] = new JsonArray($"skill-{i}") })]),
    }.ToJsonString();

    [Fact]
    public void FR384_FR621_cv_traceability_on_a_large_master_and_tailored_cv_stays_well_inside_the_budget()
    {
        var result = CareersRuleHarness.Evaluate(
            CareersRules.CvTraceability, new FakeInputs(new() { [CareersArtifacts.MasterCv] = BigMaster() }), output: BigTailored());

        Assert.Null(result.Error);
        Assert.Empty(result.Findings);
        Assert.True(result.Steps < Headroom, $"{result.Steps} steps");
    }

    [Fact]
    public void FR386_FR621_letter_traceability_on_a_large_master_cv_stays_well_inside_the_budget()
    {
        var letter = CareersSamples.CoverLetter();
        var result = CareersRuleHarness.Evaluate(
            CareersRules.LetterTraceability,
            new FakeInputs(new() { [CareersArtifacts.MasterCv] = BigMaster(), [CareersArtifacts.Job] = CareersSamples.Job }),
            output: letter);

        Assert.Null(result.Error);
        Assert.True(result.Steps < Headroom, $"{result.Steps} steps");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FR382_FR621_the_duplicate_veto_over_2000_other_runs_stays_well_inside_the_budget(bool withUrls)
    {
        // 2,000 other runs in the 180 days (from_runs lists the newest 1,000), each with its posting (with 4,000
        // characters of pasted text, so the list is several MB) and job; one of them, the newest, is the same posting.
        var others = Enumerable.Range(0, 2000).Select(i =>
        {
            var same = i == 0;
            var url = withUrls ? (same ? "https://example.com/jobs/1" : $"https://example.com/jobs/{i + 100}") : null;
            var job = same ? CareersSamples.Job : $$"""{ "company": "Company {{i}}", "title": "Engineer" }""";
            return new PriorPosting(
                Guid.CreateVersion7(), Start.AddMinutes(-(i + 1) * 60), GenericRunStatus.Completed,
                new JsonObject { ["text"] = PastedText, ["url"] = url }.ToJsonString(), job);
        }).ToList();
        var posting = new JsonObject { ["text"] = "x", ["url"] = withUrls ? "https://www.example.com/jobs/1/" : null }.ToJsonString();
        var inputs = new FakeInputs(new() { [CareersArtifacts.JobPosting] = posting, [CareersArtifacts.Job] = CareersSamples.Job });

        var result = CareersRuleHarness.Evaluate(CareersRules.DuplicatePosting, inputs, new FakeHistory(new PostingHistory(Start, others)));

        Assert.Null(result.Error);
        Assert.Equal($"D1: same posting as run {others[0].RunId} started 2027-01-10", Assert.Single(result.Findings));
        Assert.True(result.Steps < Headroom, $"{result.Steps} steps");
    }
}
