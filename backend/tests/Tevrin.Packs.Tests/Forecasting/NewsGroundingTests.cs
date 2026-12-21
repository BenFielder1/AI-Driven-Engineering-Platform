using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>FR-412: <c>forecasting.news-grounding</c> (N1–N3). FR-621 (1.1.0): the <c>news-grounding</c> rule, run as
/// the engine runs it where the old guard name is (an alias); its findings come check by check, not fact by fact.</summary>
public class NewsGroundingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IReadOnlyList<string> Check(string brief, bool news = true)
    {
        var result = Guard(new FakeInputs(new() { [ForecastingArtifacts.ForecastRequest] = S.Request(news: news) }))
            .EvaluateAsync(Context(brief), Ct).GetAwaiter().GetResult();
        return result.Ok ? [] : result.Reasons;
    }

    private static IGuard Guard(FakeInputs inputs) => ForecastingRuleHarness.Guard(ForecastingRules.NewsGrounding, inputs);

    private static GuardContext Context(string? output) => new(
        Guid.CreateVersion7(), Guid.CreateVersion7(), "news", ApprovalMode.Autonomous,
        output is null ? FactBag.Empty : FactBag.Empty.With(new StageOutputFact(ForecastingArtifacts.NewsBrief, ArtifactFormat.Json, output)));

    private static string Brief(string claim, string newsId, string quote) =>
        $$"""{ "facts": [ { "id": "f1", "claim": "{{claim}}", "newsId": "{{newsId}}", "quote": "{{quote}}" } ], "keyUncertainties": [ "u" ] }""";

    [Fact]
    public void FR412_the_grounded_brief_passes_and_a_changed_number_breaks_N3()
    {
        Assert.Empty(Check(S.NewsBrief));
        Assert.Equal(["N3: f1 states \"75\", which isn't in its quote"], Check(S.NewsBriefAttemptOne));
    }

    [Fact]
    public void FR412_N1_every_fact_cites_an_existing_news_item()
    {
        Assert.Equal(
            ["N1: f1 cites news item \"n9\", which isn't in the request"],
            Check(Brief("Rain is likely on Friday", "n9", "put the chance of rain in London on Friday")));
    }

    [Fact]
    public void FR412_N2_the_quote_is_verbatim_after_normalising_and_10_to_500_characters()
    {
        Assert.Empty(Check(Brief("Rain is likely on Friday", "n1", "PUT the  chance of rain in London on Friday")));
        Assert.Equal(
            ["N2: f1's quote isn't in news item n1"],
            Check(Brief("Rain is likely on Friday", "n1", "the chance of a downpour in London on Friday")));
        Assert.Equal(["N2: f1's quote is 7 characters; quote 10–500"], Check(Brief("Rain on Friday", "n1", "on Fri.")));
    }

    [Fact]
    public void FR412_N3_numbers_compare_as_values_and_thousands_separators_and_percent_signs_are_ignored()
    {
        Assert.Empty(Check(Brief("Rain is 70 percent likely", "n1", "put the chance of rain in London on Friday at 70%")));
        Assert.Equal(
            ["N3: f1 states \"40\", which isn't in its quote"],
            Check(Brief("It rose from 40% to 70%", "n1", "put the chance of rain in London on Friday at 70%")));
    }

    [Fact]
    public void FR412_with_no_news_items_the_facts_must_be_empty()
    {
        Assert.Empty(Check(S.NewsBriefNoNews, news: false));
        Assert.Equal(
            ["N1: the request has no news items, so facts must be empty; there are 2"],
            Check(S.NewsBrief, news: false));
    }

    [Fact]
    public async Task FR412_the_guard_checks_the_stage_output_against_the_run_request()
    {
        var guard = Guard(new FakeInputs(new() { [ForecastingArtifacts.ForecastRequest] = S.Request() }));

        Assert.True((await guard.EvaluateAsync(Context(S.NewsBrief), Ct)).Ok);
        Assert.Equal(["N3: f1 states \"75\", which isn't in its quote"], (await guard.EvaluateAsync(Context(S.NewsBriefAttemptOne), Ct)).Reasons);
        Assert.Equal(["forecasting.news-grounding: there is no news_brief to check."], (await guard.EvaluateAsync(Context(null), Ct)).Reasons);
        Assert.Equal(
            ["forecasting.news-grounding: the run has no forecast_request."],
            (await Guard(new FakeInputs([])).EvaluateAsync(Context(S.NewsBrief), Ct)).Reasons);
        Assert.StartsWith(
            "forecasting.news-grounding: forecast_request is not valid JSON",
            Assert.Single((await Guard(new FakeInputs(new() { [ForecastingArtifacts.ForecastRequest] = "{ nope" })).EvaluateAsync(Context(S.NewsBrief), Ct)).Reasons),
            StringComparison.Ordinal);
    }

    [Fact]
    public void FR412_FR621_findings_of_several_facts_come_check_by_check()
    {
        var brief = """
            { "facts": [
              { "id": "f1", "claim": "It rose to 75%", "newsId": "n9", "quote": "put the chance of rain in London on Friday" },
              { "id": "f2", "claim": "Rain on Friday", "newsId": "n1", "quote": "a downpour in London on Friday" }
            ], "keyUncertainties": [ "u" ] }
            """;

        Assert.Equal(
            [
                "N1: f1 cites news item \"n9\", which isn't in the request",
                "N2: f2's quote isn't in news item n1",
                "N3: f1 states \"75\", which isn't in its quote",
            ],
            Check(brief));
    }

    [Fact]
    public void FR412_FR621_fifty_facts_on_twenty_long_news_items_stay_well_inside_the_budget()
    {
        var text = string.Join(" ", Enumerable.Range(0, 400).Select(i => $"word{i} rose {i}%"));
        var news = new System.Text.Json.Nodes.JsonArray([.. Enumerable.Range(0, 20).Select(i => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject { ["id"] = $"n{i}", ["text"] = text })]);
        var facts = new System.Text.Json.Nodes.JsonArray([.. Enumerable.Range(0, 50).Select(i => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
        {
            ["id"] = $"f{i + 1}", ["claim"] = $"word{i} rose {i}%", ["newsId"] = $"n{i % 20}", ["quote"] = $"word{i} rose {i}%",
        })]);
        var request = new System.Text.Json.Nodes.JsonObject { ["market"] = "m", ["news"] = news }.ToJsonString();
        var brief = new System.Text.Json.Nodes.JsonObject { ["facts"] = facts, ["keyUncertainties"] = new System.Text.Json.Nodes.JsonArray("u") }.ToJsonString();

        var result = ForecastingRuleHarness.Evaluate(ForecastingRules.NewsGrounding, new FakeInputs(new() { [ForecastingArtifacts.ForecastRequest] = request }), brief);

        Assert.Null(result.Error);
        Assert.Empty(result.Findings);
        Assert.True(result.Steps < Engine.Domain.Formulas.FormulaLimits.MaxCheckRuleSteps / 2, $"{result.Steps} steps");
    }

    /// <summary>FR-412, FR-621: a brief at the schema's limits (60 facts with 2,000-character claims, quotes up to 2,000
    /// characters, ids of 10) on 30 news items of 20,000 characters is checked within the budget: no <c>FORMULA_LIMIT</c>
    /// (the brief, over 100,000 characters as JSON, is never written out as text), and every fact is checked.</summary>
    [Fact]
    public void FR412_FR621_a_brief_at_the_schema_maximum_stays_inside_the_limits()
    {
        static string Words(int index, int length)
        {
            var text = new System.Text.StringBuilder();
            for (var w = 0; text.Length < length; w++)
            {
                text.Append(System.Globalization.CultureInfo.InvariantCulture, $"item{index} said {w % 97} rose ");
            }

            return text.ToString(0, length);
        }

        static string Padded(string text) => (text + " " + string.Concat(Enumerable.Repeat("and then it rained ", 110)))[..2_000];

        var news = new System.Text.Json.Nodes.JsonArray([.. Enumerable.Range(0, 30).Select(i => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
        {
            ["id"] = $"n{i}", ["text"] = Words(i, 20_000),
        })]);
        // Even facts quote 400 characters of their item verbatim (N2 searches the whole item) and claim its numbers again
        // (N3), padded to 2,000 characters with words; odd facts quote 2,000 characters (N2: too long) and claim no number.
        var facts = new System.Text.Json.Nodes.JsonArray([.. Enumerable.Range(0, 60).Select(i => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
        {
            ["id"] = $"fact{i:D2}xxxx",
            ["claim"] = Padded(i % 2 == 0 ? Words(i % 30, 400).TrimEnd() : string.Empty),
            ["newsId"] = $"n{i % 30}",
            ["quote"] = i % 2 == 0 ? Words(i % 30, 400).TrimEnd() : Words(i % 30, 2_000),
        })]);
        var request = new System.Text.Json.Nodes.JsonObject { ["market"] = "m", ["news"] = news }.ToJsonString();
        var brief = new System.Text.Json.Nodes.JsonObject { ["facts"] = facts, ["keyUncertainties"] = new System.Text.Json.Nodes.JsonArray("u") }.ToJsonString();
        Assert.True(brief.Length > 100_000, $"{brief.Length} characters");

        var result = ForecastingRuleHarness.Evaluate(ForecastingRules.NewsGrounding, new FakeInputs(new() { [ForecastingArtifacts.ForecastRequest] = request }), brief);

        Assert.Null(result.Error);
        Assert.Equal(30, result.Findings.Count);
        Assert.All(result.Findings, f => Assert.Matches("^N2: fact[0-9]{2}xxxx's quote is [0-9]+ characters; quote 10–500$", f));
        Assert.True(result.Steps < Engine.Domain.Formulas.FormulaLimits.MaxCheckRuleSteps, $"{result.Steps} steps");
    }

    /// <summary>FR-412: a brief that isn't a JSON object (a list, text, a number) is reported once, as 0.9.0 did.</summary>
    [Theory]
    [InlineData("""[ { "facts": [] } ]""")]
    [InlineData("""[]""")]
    [InlineData("\"a brief\"")]
    [InlineData("42")]
    [InlineData("true")]
    public void FR412_FR621_a_brief_that_isnt_an_object_is_reported(string brief)
    {
        Assert.Equal(["forecasting.news-grounding: news_brief is not a JSON object."], Check(brief));
    }
}
