using System.Text.Json.Serialization;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Stack;

public static partial class StackProfile
{
    // ---------------------------------------------------------------- the recommendation (FR-642–FR-645)

    private static StackProfileRecommendation? ToRecommendation(RawRecommendation? raw) => raw is null
        ? null
        : new StackProfileRecommendation
        {
            Fits = raw.Fits ?? false,
            Summary = raw.Summary?.Trim() ?? string.Empty,
            Choices =
            [
                .. (raw.Choices ?? []).OfType<RawRecommendedChoice>()
                    .Where(c => Blank(c.Choice) is not null && Blank(c.Option) is not null)
                    .Select(c => new StackRecommendedChoice(
                        c.Choice!.Trim(),
                        c.Option!.Trim(),
                        c.Reason?.Trim() ?? string.Empty,
                        [.. (c.Alternatives ?? []).OfType<RawAdvicePick>().Where(a => Blank(a.Option) is not null).Select(a => new StackAdvicePick(a.Option!.Trim(), a.Reason?.Trim() ?? string.Empty))],
                        EnumStrings.TryParse<StackConnectionState>(c.Connection, out var state) ? state : null)),
            ],
            Uncovered = [.. (raw.Uncovered ?? []).OfType<RawAdviceGap>().Where(g => Blank(g.Part) is not null).Select(g => new StackAdviceGap(g.Part!.Trim(), g.Note?.Trim() ?? string.Empty))],
            DifferentStack = Blank(raw.DifferentStack),
        };

    private static RawRecommendation? ToRaw(StackProfileRecommendation? r) => r is null
        ? null
        : new RawRecommendation
        {
            Fits = r.Fits,
            Summary = r.Summary,
            Choices =
            [
                .. r.Choices.Select(c => new RawRecommendedChoice
                {
                    Choice = c.Choice,
                    Option = c.Option,
                    Reason = c.Reason,
                    Alternatives = [.. c.Alternatives.Select(a => new RawAdvicePick { Option = a.Option, Reason = a.Reason })],
                    Connection = c.Connection?.ToWire(),
                }),
            ],
            Uncovered = [.. r.Uncovered.Select(g => new RawAdviceGap { Part = g.Part, Note = g.Note })],
            DifferentStack = r.DifferentStack,
        };

    private sealed class RawRecommendation
    {
        public bool? Fits { get; set; }

        public string? Summary { get; set; }

        public List<RawRecommendedChoice?>? Choices { get; set; }

        public List<RawAdviceGap?>? Uncovered { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? DifferentStack { get; set; }
    }

    private sealed class RawRecommendedChoice
    {
        public string? Choice { get; set; }

        public string? Option { get; set; }

        public string? Reason { get; set; }

        public List<RawAdvicePick?>? Alternatives { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Connection { get; set; }
    }

    private sealed class RawAdvicePick
    {
        public string? Option { get; set; }

        public string? Reason { get; set; }
    }

    private sealed class RawAdviceGap
    {
        public string? Part { get; set; }

        public string? Note { get; set; }
    }
}
