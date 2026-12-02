using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>
/// FR-398–FR-405: the content studio's samples and scripted Fake replies, shared by the end-to-end tests
/// (<c>StudioPackTests</c>, CI only) and the pack's unit tests (<c>Tevrin.Pack.Studio.Tests</c>, which link this file and
/// check every sample against the schemas and the §4.89–§4.92 rules). The brief targets 1 minute, so a script passes S5
/// with 120–180 words at the channel's 150 words per minute.
/// </summary>
public static class StudioFlowSamples
{
    /// <summary>§4.89's source <c>s1</c>.</summary>
    public const string InflationSource = "UK CPI inflation fell to 2.3% in April 2024, the ONS said.";

    public const string RatesSource = "The Bank of England held Bank Rate at 5.25% in May 2024. Seven members voted to hold and two voted to cut.";

    public const string BannedPhrase = "smash that like button";

    public const string ChannelProfile = """
        {
          "channelName": "Money, Plainly",
          "audience": "UK savers who want plain answers",
          "pillars": ["saving", "inflation"],
          "tone": "calm and plain-spoken",
          "wordsPerMinute": 150,
          "defaultMinutes": 8,
          "bannedPhrases": ["smash that like button"],
          "locale": "en-GB"
        }
        """;

    /// <summary>A content brief with the two sources, a 1-minute target and <paramref name="allowRepeat"/>.</summary>
    public static string Brief(bool allowRepeat = false) => Write(new JsonObject
    {
        ["idea"] = "What falling inflation means for savers",
        ["sources"] = new JsonArray(
            new JsonObject { ["id"] = "s1", ["title"] = "ONS: Consumer price inflation, April 2024", ["url"] = "https://ons.example/cpi-april-2024", ["publishedAt"] = "2024-05-22", ["text"] = InflationSource },
            new JsonObject { ["id"] = "s2", ["title"] = "Bank of England: May 2024 rate decision", ["text"] = RatesSource }),
        ["targetMinutes"] = 1,
        ["allowRepeat"] = allowRepeat,
    });

    /// <summary>The topic scout's reply for <paramref name="workingTitle"/>.</summary>
    public static string Topic(string workingTitle = "What falling inflation means for your savings") => Write(new JsonObject
    {
        ["workingTitle"] = workingTitle,
        ["angle"] = "Inflation is down, but rates are not, so cash savers are ahead for now.",
        ["audienceQuestion"] = "Should I keep my savings in cash?",
        ["keyQuestions"] = new JsonArray("How far has inflation fallen?", "What did the Bank of England do?"),
    });

    /// <summary>A fact: <c>{ id, claim, sourceId, quote }</c>.</summary>
    public static JsonObject Fact(string id, string claim, string sourceId, string quote) =>
        new() { ["id"] = id, ["claim"] = claim, ["sourceId"] = sourceId, ["quote"] = quote };

    private static JsonObject F2() => Fact("f2", "The Bank of England held Bank Rate at 5.25% in May 2024", "s2", "held Bank Rate at 5.25% in May 2024");

    private static JsonObject F3() => Fact("f3", "Two members voted to cut", "s2", "two voted to cut");

    /// <summary>§4.89 attempt 1: f1 states 2.1 against a quote of 2.3 (R3), and f2 quotes words s1 doesn't have (R2).</summary>
    public static string NotesAttemptOne => Write(new JsonObject
    {
        ["facts"] = new JsonArray(
            Fact("f1", "Inflation fell to 2.1% in April 2024", "s1", "inflation fell to 2.3%"),
            Fact("f2", "Inflation dropped sharply", "s1", "inflation dropped sharply"),
            F3()),
        ["openQuestions"] = new JsonArray(),
    });

    /// <summary>§4.89 attempt 2: grounded notes (passes R1–R4).</summary>
    public static string Notes => Write(new JsonObject
    {
        ["facts"] = new JsonArray(
            Fact("f1", "UK CPI inflation fell to 2.3% in April 2024", "s1", "CPI inflation fell to 2.3% in April 2024"),
            F2(),
            F3()),
        ["openQuestions"] = new JsonArray("Where will inflation go next?"),
    });

    /// <summary>A filler line of exactly ten words with no number (a transition, so it needs no facts).</summary>
    public const string Filler = "Here is what that means for the money you keep.";

    /// <summary>A script line <c>{ kind, text, factIds }</c>.</summary>
    public static JsonObject Line(string kind, string text, params string[] factIds) =>
        new() { ["kind"] = kind, ["text"] = text, ["factIds"] = new JsonArray([.. factIds.Select(id => JsonValue.Create(id))]) };

    /// <summary>
    /// A script: the hook (citing f1), section <c>s1</c> with <paramref name="lines"/>, section <c>s2</c> with a claim on f2
    /// and ten-word filler lines until the spoken words reach at least <paramref name="words"/>, and a cta outro.
    /// </summary>
    public static string Script(int words, params JsonObject[] lines)
    {
        const string hook = "Inflation is down, so is your cash finally safe?";
        const string outro = "Tell me in the comments what you are doing with your savings.";
        var first = new JsonArray([.. lines]);
        var second = new JsonArray(Line("claim", "The Bank of England held rates at 5.25% in May 2024.", "f2"));
        int Count(string text) => text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
        var total = Count(hook) + Count(outro) + lines.Sum(l => Count((string)l["text"]!)) + Count((string)second[0]!["text"]!);
        for (; total < words; total += Count(Filler))
        {
            second.Add(Line("transition", Filler));
        }

        return Write(new JsonObject
        {
            ["hook"] = new JsonObject { ["text"] = hook, ["factIds"] = new JsonArray("f1") },
            ["sections"] = new JsonArray(
                new JsonObject { ["id"] = "s1", ["heading"] = "What happened", ["broll"] = "The ONS inflation chart", ["lines"] = first },
                new JsonObject { ["id"] = "s2", ["heading"] = "What it means", ["lines"] = second }),
            ["outro"] = new JsonObject { ["text"] = outro, ["factIds"] = new JsonArray() },
        });
    }

    /// <summary>§4.90 attempt 1: "It fell to 2.1%" cites f1 (S3), and "Inflation is under control now" cites nothing (S1).</summary>
    public static string ScriptAttemptOne => Script(
        150,
        Line("claim", "UK inflation fell to 2.3% in April 2024.", "f1"),
        Line("claim", "It fell to 2.1%.", "f1"),
        Line("claim", "Inflation is under control now."));

    /// <summary>§4.90 attempt 2: the numbers fixed, and "This proves rates will be cut" a claim citing f1 (the guard passes;
    /// the fact-checker rejects "proves").</summary>
    public static string ScriptAttemptTwo => Script(
        150,
        Line("claim", "UK inflation fell to 2.3% in April 2024.", "f1"),
        Line("claim", "That is down from where it was.", "f1"),
        Line("claim", "This proves rates will be cut.", "f1"));

    /// <summary>§4.90 attempt 3: the view becomes an opinion with no number (passes).</summary>
    public static string ScriptFinal => Script(
        150,
        Line("claim", "UK inflation fell to 2.3% in April 2024.", "f1"),
        Line("claim", "That is down from where it was.", "f1"),
        Line("opinion", "Some economists expect that to make rate cuts likelier."));

    public const string Pass = """{ "verdict": "pass", "findings": [] }""";

    /// <summary>A pass with one <c>warning</c> (carried into the production pack).</summary>
    public const string PassWithWarning = """
        { "verdict": "pass", "findings": [ { "path": "hook", "claim": "finally safe", "reason": "'finally safe' is loaded; f1 gives a figure", "severity": "warning" } ] }
        """;

    /// <summary>§4.90 attempt 2's fact-checker answer.</summary>
    public const string ProvesRejected = """
        { "verdict": "reject", "findings": [ { "path": "sections[0].lines[2]", "claim": "This proves rates will be cut", "reason": "'proves' claims a cause; f1 reports a figure", "severity": "error" } ] }
        """;

    /// <summary>The editor's reply: <paramref name="route"/> with <paramref name="reason"/>.</summary>
    public static string Edit(string route = "continue", string? reason = null)
    {
        var review = new JsonObject
        {
            ["route"] = route,
            ["scores"] = new JsonObject { ["hook"] = 4, ["clarity"] = 4, ["accuracy"] = 5, ["pacing"] = 3 },
            ["notes"] = new JsonArray("Tighten the second section."),
        };
        if (reason is not null)
        {
            review["route_reason"] = reason;
        }

        return Write(review);
    }

    /// <summary>A package with <paramref name="title"/>, resting on f1.</summary>
    public static string Package(string title) => Write(new JsonObject
    {
        ["title"] = title,
        ["thumbnailText"] = "Inflation at 2.3%",
        ["thumbnailBrief"] = "A falling line chart behind a piggy bank.",
        ["description"] = "UK inflation fell to 2.3% in April 2024.\nWhat it means for cash savers.",
        ["factIds"] = new JsonArray("f1"),
    });

    public const string TitleV1 = "UK Inflation Fell to 2.3%: What It Means for Savers";

    /// <summary>Too short for P1 (20–70 characters).</summary>
    public const string TitleTooShort = "Inflation";

    public const string TitleV2 = "Is Your Cash Finally Beating Inflation?";

    public const string TitleV3 = "Inflation Is Down to 2.3%. Here's Your Savings Plan";

    /// <summary>§4.91's P2 example: 2 isn't among f1's numbers.</summary>
    public const string TitleUnsupported = "Inflation Hit 2% — What It Means for Your Savings";

    private static readonly JsonSerializerOptions Compact = new() { WriteIndented = false };

    private static string Write(JsonNode node) => node.ToJsonString(Compact);
}
