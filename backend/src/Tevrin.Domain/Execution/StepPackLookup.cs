using Tevrin.Domain.Specs;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Execution;

/// <summary>A lookup's answer: the text for the model, and whether it is what was asked for.</summary>
public sealed record StepPackLookupResult(bool Found, string Text);

/// <summary>
/// FR-629: the answers of <c>read_spec_section</c> and <c>read_plan_step</c>, which return any part of the specification and
/// plan the step pack only lists. Something that doesn't exist gets a plain answer with the closest matches.
/// </summary>
public static class StepPackLookup
{
    public const string ReadSpecSectionTool = "read_spec_section";

    public const string ReadPlanStepTool = "read_plan_step";

    /// <summary>Close matches listed for something that wasn't found.</summary>
    public const int MaxCloseMatches = 5;

    private const int MaxEchoLength = 80;

    private const double MinSimilarity = 0.3;

    /// <summary>
    /// The full text of a requirement (<c>FR-3</c>) or of the section with a heading (its title or index key). When a title is
    /// repeated, the first section is returned with the keys of the others.
    /// </summary>
    public static StepPackLookupResult SpecSection(SpecificationIndex specification, string? query)
    {
        ArgumentNullException.ThrowIfNull(specification);
        var headings = specification.FindHeadings(query);
        var requirement = specification.FindRequirement(query)
            ?? (headings.Count == 0 ? specification.FindRequirement(RequirementParser.LeadingId(query?.Trim().TrimStart('#'))) : null);
        if (requirement is not null)
        {
            return new StepPackLookupResult(true, requirement.Text);
        }

        if (headings.Count > 0)
        {
            var others = headings.Skip(1).Select(h => h.Key).ToList();
            var note = others.Count == 0 ? string.Empty : $"\n\n[Other sections have this title too. Their keys: {string.Join(", ", others)}]";
            return new StepPackLookupResult(true, specification.SectionText(headings[0]) + note);
        }

        var asked = StepPackText.Cap(CodeGeneration.OneLine(query ?? string.Empty), MaxEchoLength);
        return new StepPackLookupResult(false, NotFound($"The specification has no heading or requirement \"{asked}\".", CloseSpecMatches(specification, asked)));
    }

    /// <summary>A plan step's whole entry, its status, and what it changed once it completed.</summary>
    public static StepPackLookupResult PlanStep(IReadOnlyList<StepPackStep> steps, int number)
    {
        ArgumentNullException.ThrowIfNull(steps);
        if (steps.FirstOrDefault(s => s.Number == number) is { } step)
        {
            var work = step.Status == StepStatus.Completed ? "\n\n" + StepPackText.Work(step) : string.Empty;
            return new StepPackLookupResult(true, $"Status: {step.Status.ToWire()}\n{StepPackText.Entry(step)}{work}");
        }

        var close = steps.OrderBy(s => Math.Abs((long)s.Number - number)).ThenBy(s => s.Number).Take(MaxCloseMatches)
            .OrderBy(s => s.Number).Select(s => $"{StepPackText.Number(s.Number)}. {CodeGeneration.OneLine(s.Title)}");
        return new StepPackLookupResult(false, NotFound($"The plan has no step {StepPackText.Number(number)}.", close));
    }

    private static IEnumerable<string> CloseSpecMatches(SpecificationIndex specification, string asked)
    {
        if (RequirementParser.LeadingId(asked) is { } id)
        {
            var number = NumberOf(id);
            return specification.Requirements.OrderBy(r => Math.Abs(NumberOf(r.Id) - number)).ThenBy(r => NumberOf(r.Id))
                .Take(MaxCloseMatches).OrderBy(r => NumberOf(r.Id)).Select(SpecificationIndex.Label);
        }

        var close = specification.Headings.Select(h => (Text: CodeGeneration.OneLine(h.Title), Score: Similarity(asked, h.Title)))
            .Concat(specification.Requirements.Select(r => (Text: SpecificationIndex.Label(r), Score: Similarity(asked, r.Title))))
            .Where(m => m.Score >= MinSimilarity)
            .OrderByDescending(m => m.Score)
            .Select(m => m.Text)
            .Distinct(StringComparer.Ordinal)
            .Take(MaxCloseMatches)
            .ToList();

        // Nothing is close: the top of the document says what there is.
        return close.Count > 0 || specification.Headings.Count == 0
            ? close
            : specification.Headings.Where(h => h.Level == specification.Headings.Min(o => o.Level)).Select(h => CodeGeneration.OneLine(h.Title));
    }

    private static long NumberOf(string id) => long.Parse(id.AsSpan(3), System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>How alike two titles are, 0 to 1 (shared letter pairs), so typos, plurals and part titles are close.</summary>
    private static double Similarity(string left, string right)
    {
        var (a, b) = (Pairs(left), Pairs(right));
        return a.Count == 0 || b.Count == 0 ? 0 : 2.0 * a.Intersect(b, StringComparer.Ordinal).Count() / (a.Count + b.Count);
    }

    private static HashSet<string> Pairs(string text)
    {
        var letters = string.Concat(text.ToLowerInvariant().Where(char.IsLetterOrDigit));
        return [.. Enumerable.Range(0, Math.Max(0, letters.Length - 1)).Select(i => letters.Substring(i, 2))];
    }

    private static string NotFound(string message, IEnumerable<string> close) =>
        StepPackText.List(close) is { } list ? $"{message} Close matches:\n{list}" : message;
}
