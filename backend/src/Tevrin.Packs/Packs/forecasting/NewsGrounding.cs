using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Forecasting;

/// <summary>A number found in a text: its digits as written (for messages) and its value.</summary>
public sealed record TextNumber(string Raw, decimal Value);

/// <summary>
/// The grounding text rules FR-412 shares with the studio (a pack can't reference another pack, so they're repeated
/// here): §4.89's normalisation (whitespace collapsed, curly quotes and dashes straight, lower-case) and the §4.80 number
/// rule (a run of digits with an optional decimal part, thousands separators removed, currency symbols and <c>%</c>
/// ignored, values compared as numbers).
/// </summary>
public static partial class ForecastText
{
    [GeneratedRegex(@"(?<![0-9.,])[£$€¥]?(?<number>[0-9]{1,3}(?:,[0-9]{3})+(?:\.[0-9]+)?|[0-9]+(?:\.[0-9]+)?)", RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Whitespace();

    public static string Normalise(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            builder.Append(c switch
            {
                '‘' or '’' or '‚' or '‛' or '′' => '\'',
                '“' or '”' or '„' or '‟' or '″' => '"',
                '‐' or '‑' or '‒' or '–' or '—' or '―' or '−' => '-',
                _ => c,
            });
        }

        return Whitespace().Replace(builder.ToString(), " ").Trim().ToLowerInvariant();
    }

    /// <summary>The numbers of <paramref name="text"/>, in order.</summary>
    public static IReadOnlyList<TextNumber> Numbers(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        return [.. Number().Matches(text).Select(m => m.Groups["number"].Value).Select(raw => new TextNumber(
            raw, decimal.Parse(raw.Replace(",", string.Empty, StringComparison.Ordinal), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)))];
    }

    /// <summary>The numbers of <paramref name="text"/> whose value isn't among <paramref name="source"/>'s, each once.</summary>
    public static IReadOnlyList<TextNumber> Unsupported(string? text, string? source)
    {
        var allowed = Numbers(source).Select(n => n.Value).ToHashSet();
        var seen = new HashSet<decimal>();
        return [.. Numbers(text).Where(n => !allowed.Contains(n.Value) && seen.Add(n.Value))];
    }
}

/// <summary>
/// FR-412: the news grounding rules, pure. Every <c>news_brief</c> fact cites a pasted news item (N1), quotes it
/// verbatim (N2, the §4.89 R2 rule: 10–500 characters, a substring after normalising) and states no number its quote
/// doesn't (N3). With no news items, <c>facts</c> must be empty. Findings come in fact order.
/// </summary>
public static class NewsGroundingRules
{
    public const int MinQuote = 10;

    public const int MaxQuote = 500;

    public static IReadOnlyList<string> Check(NewsBrief brief, ForecastRequest request)
    {
        ArgumentNullException.ThrowIfNull(brief);
        ArgumentNullException.ThrowIfNull(request);
        var findings = new List<string>();
        if (request.News.Count == 0 && brief.Facts.Count > 0)
        {
            findings.Add($"N1: the request has no news items, so facts must be empty; there are {Count(brief.Facts.Count)}");
            return findings;
        }

        var items = request.News
            .GroupBy(n => n.Id, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => ForecastText.Normalise(g.First().Text), StringComparer.Ordinal);
        for (var i = 0; i < brief.Facts.Count; i++)
        {
            var fact = brief.Facts[i];
            var name = string.IsNullOrWhiteSpace(fact.Id) ? $"facts[{Count(i)}]" : fact.Id;
            var quote = ForecastText.Normalise(fact.Quote);
            if (!items.TryGetValue(fact.NewsId, out var text))
            {
                findings.Add($"N1: {name} cites news item \"{fact.NewsId}\", which isn't in the request");
            }
            else if (quote.Length is < MinQuote or > MaxQuote)
            {
                findings.Add($"N2: {name}'s quote is {Count(quote.Length)} characters; quote {MinQuote}–{MaxQuote}");
            }
            else if (!text.Contains(quote, StringComparison.Ordinal))
            {
                findings.Add($"N2: {name}'s quote isn't in news item {fact.NewsId}");
            }

            foreach (var number in ForecastText.Unsupported(fact.Claim, fact.Quote))
            {
                findings.Add($"N3: {name} states \"{number.Raw}\", which isn't in its quote");
            }
        }

        return findings;
    }

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>FR-412: <c>forecasting.news-grounding</c>, the engine adapter of <see cref="NewsGroundingRules"/>: it
/// validates the news analyst's <c>news_brief</c> (the stage output) against the run's <c>forecast_request</c>, failing
/// with one reason per finding (fed back to the next attempt).</summary>
public sealed class NewsGroundingGuard(IForecastingInputsSource inputs) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Facts.Get<StageOutputFact>() is not { } output)
        {
            return GuardResult.Fail("forecasting.news-grounding: there is no news_brief to check.");
        }

        var request = await inputs.ReadArtifactAsync(context.RunId, ForecastingArtifacts.ForecastRequest, cancellationToken).ConfigureAwait(false);
        if (request is null)
        {
            return GuardResult.Fail("forecasting.news-grounding: the run has no forecast_request.");
        }

        try
        {
            var findings = NewsGroundingRules.Check(NewsBrief.Read(output.Content), ForecastRequest.Read(request));
            return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("forecasting.news-grounding: " + e.Message);
        }
    }
}
