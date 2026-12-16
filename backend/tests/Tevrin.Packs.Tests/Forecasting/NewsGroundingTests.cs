using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;
using S = Tevrin.IntegrationTests.Pipelines.ForecastFlowSamples;

namespace Tevrin.Packs.Forecasting.Tests;

/// <summary>FR-412: <c>forecasting.news-grounding</c> (N1–N3).</summary>
public class NewsGroundingTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static IReadOnlyList<string> Check(string brief, bool news = true) =>
        NewsGroundingRules.Check(NewsBrief.Read(brief), ForecastRequest.Read(S.Request(news: news)));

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
        var guard = new NewsGroundingGuard(new FakeInputs(new() { [ForecastingArtifacts.ForecastRequest] = S.Request() }));
        GuardContext Context(string? output) => new(
            Guid.CreateVersion7(), Guid.CreateVersion7(), "news", ApprovalMode.Autonomous,
            output is null ? FactBag.Empty : FactBag.Empty.With(new StageOutputFact(ForecastingArtifacts.NewsBrief, ArtifactFormat.Json, output)));

        Assert.True((await guard.EvaluateAsync(Context(S.NewsBrief), Ct)).Ok);
        Assert.Equal(["N3: f1 states \"75\", which isn't in its quote"], (await guard.EvaluateAsync(Context(S.NewsBriefAttemptOne), Ct)).Reasons);
        Assert.Equal(["forecasting.news-grounding: there is no news_brief to check."], (await guard.EvaluateAsync(Context(null), Ct)).Reasons);
        Assert.Equal(
            ["forecasting.news-grounding: the run has no forecast_request."],
            (await new NewsGroundingGuard(new FakeInputs([])).EvaluateAsync(Context(S.NewsBrief), Ct)).Reasons);
    }
}
