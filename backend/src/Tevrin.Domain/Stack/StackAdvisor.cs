using System.Text;
using System.Text.Json;
using Tevrin.Domain.Agents;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Stack;

/// <summary>
/// FR-642, §4.138: the Stack Advisor's pure rules. <see cref="CheckReply"/> reads its JSON answer and accepts only catalog options
/// that fit together (<see cref="StackCompatibility"/>, as for a hand-picked stack); <see cref="CorrectiveFeedback"/> is the one
/// corrective attempt's; <see cref="Settle"/> chooses the hosts by the Owner's connections; <see cref="ToProfile"/> makes the
/// <c>stack_profile</c>.
/// </summary>
public static partial class StackAdvisor
{
    public const int MaxAlternatives = 2;

    public const int MaxReasonLength = StackProfile.MaxTextLength;

    public const int MaxSummaryLength = 2_000;

    public const int MaxGaps = 20;

    /// <summary>The choices the advisor decides, in evaluation order. The VCS is the repository's, and the local dev loop takes its default (R12).</summary>
    public static IReadOnlyList<string> Choices { get; } =
    [
        StackChoices.Frontend, StackChoices.Backend, StackChoices.Data, StackChoices.FrontendHost, StackChoices.BackendHost, StackChoices.DatabaseHost,
    ];

    /// <summary>The first line of the corrective attempt's feedback.</summary>
    public const string RejectedPrefix = "Your previous recommendation was rejected";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { MaxDepth = 16 };

    // ---------------------------------------------------------------- the reply

    /// <summary>
    /// FR-642: the reply as advice, or <c>STACK_PROFILE_INVALID</c> with every reason as details: not one JSON object, a choice
    /// missing, an option that isn't in the catalog, more than two alternatives, a reason missing or too long, or options that
    /// don't fit together (with <paramref name="vcs"/>, the repository's host).
    /// </summary>
    public static Result<StackAdvice> CheckReply(string reply, StackCatalog catalog, StackVcsPick vcs)
    {
        ArgumentNullException.ThrowIfNull(reply);
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(vcs);
        RawAdvice? raw = null;
        if (AgentOutput.ExtractJsonObject(reply) is { } json)
        {
            try
            {
                raw = JsonSerializer.Deserialize<RawAdvice>(json, Json);
            }
            catch (JsonException)
            {
                raw = null;
            }
        }

        if (raw is null)
        {
            return Invalid(["reply: must be one JSON object in the shape you were given."]);
        }

        var errors = new List<string>();
        if (raw.Fits is null)
        {
            errors.Add("fits: is required (true or false).");
        }

        var summary = Text(raw.Summary, "summary", MaxSummaryLength, errors);
        var gaps = Gaps(raw.Uncovered, errors);
        if (raw.Fits == false)
        {
            // §4.138 rule 5: "nothing fits" is an answer; its layers, if any, are ignored.
            if (gaps.Count == 0)
            {
                errors.Add("uncovered: name what the catalog can't cover when 'fits' is false.");
            }

            return errors.Count > 0 ? Invalid(errors) : Result.Success(new StackAdvice { Fits = false, Summary = summary, Uncovered = gaps });
        }

        var layers = new Dictionary<string, StackAdviceLayer>(StringComparer.Ordinal);
        foreach (var id in Choices)
        {
            if (Layer(raw.Layers?.GetValueOrDefault(id), catalog.Choice(id), $"layers.{id}", errors) is { } layer)
            {
                layers[id] = layer;
            }
        }

        var originModel = Blank(raw.OriginModel) is { } model && model != StackIds.None ? model : null;
        if (originModel is not null && catalog.Choice(StackChoices.OriginModel).Find(originModel) is null)
        {
            errors.Add($"originModel: '{originModel}' is not one of {string.Join(", ", catalog.Choice(StackChoices.OriginModel).Options.Select(o => o.Id))}.");
        }

        var differentStack = Blank(raw.DifferentStack);
        if (differentStack is { Length: > MaxReasonLength })
        {
            errors.Add($"differentStack: may be at most {MaxReasonLength} characters.");
        }

        if (errors.Count == 0)
        {
            CheckFit(layers, originModel, catalog, vcs, errors);
        }

        return errors.Count > 0
            ? Invalid(errors)
            : Result.Success(new StackAdvice
            {
                Fits = true,
                Summary = summary,
                Layers = layers,
                OriginModel = originModel,
                Uncovered = gaps,
                DifferentStack = differentStack,
            });
    }

    /// <summary>FR-642: the corrective attempt's feedback: every reason, and the options each layer may name.</summary>
    public static string CorrectiveFeedback(DomainError error, StackCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(catalog);
        var sb = new StringBuilder(RejectedPrefix).Append(":\n");
        foreach (var detail in error.Details.Count > 0 ? error.Details : [error.Message])
        {
            sb.Append("- ").Append(detail).Append('\n');
        }

        sb.Append("\nName only these catalog options, each in its own layer, and only ones that fit together:\n");
        foreach (var id in Choices.Append(StackChoices.OriginModel))
        {
            sb.Append("- ").Append(id).Append(": ").Append(string.Join(", ", catalog.Choice(id).Options.Select(o => o.Id))).Append('\n');
        }

        return sb.Append("\nReturn the complete answer again, as one JSON object and nothing else.").ToString();
    }

    /// <summary>
    /// FR-642: the catalog for the prompt: each choice's options with their descriptions (<c>none</c> included), then the
    /// catalog's compatibility rules, so the advisor can name options that fit together the first time.
    /// </summary>
    public static string CatalogText(StackCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        var sb = new StringBuilder();
        foreach (var id in Choices.Append(StackChoices.OriginModel))
        {
            sb.Append("### ").Append(id).Append('\n');
            foreach (var option in catalog.Choice(id).Options)
            {
                sb.Append("- ").Append(option.Id).Append(": ").Append(option.Name).Append(". ").Append(option.Description).Append('\n');
            }

            sb.Append('\n');
        }

        sb.Append("### Rules\n");
        foreach (var constraint in catalog.Rules.Constraints.Where(c => c.Choices.Any(Choices.Contains)))
        {
            sb.Append("- ").Append(string.Join(", ", constraint.Options)).Append(" (").Append(string.Join(", ", constraint.Choices)).Append(") ")
                .Append(constraint.State == StackOptionState.Forbidden ? "not allowed" : "allowed with a caveat")
                .Append(Clauses(" when ", constraint.When)).Append(Clauses(" unless ", constraint.Unless)).Append('\n');
        }

        foreach (var rule in catalog.Rules.OriginModel)
        {
            sb.Append("- originModel").Append(Clauses(" when ", rule.When)).Append(": ")
                .Append(rule.Allowed.Count == 0 ? "null" : string.Join(" or ", rule.Allowed)).Append('\n');
        }

        return sb.ToString().TrimEnd();
    }

    private static string Clauses(string word, IReadOnlyList<StackClause> clauses) => clauses.Count == 0
        ? string.Empty
        : word + string.Join(" or ", clauses.Select(c => string.Join(" and ", c.Facts.Select(f =>
            f.Value.In.Count > 0 ? $"{f.Key} is {string.Join("/", f.Value.In)}" : $"{f.Key} is not {string.Join("/", f.Value.NotIn)}"))));

    private static Result<StackAdvice> Invalid(IReadOnlyList<string> details) =>
        Result.Failure<StackAdvice>(new DomainError(ErrorCodes.StackProfileInvalid, $"The stack recommendation is invalid: {string.Join("; ", details)}") { Details = details });

    private static StackAdviceLayer? Layer(RawLayer? raw, StackChoice choice, string field, List<string> errors)
    {
        if (raw is null)
        {
            errors.Add($"{field}: is required (use option 'none' when the brief doesn't need it).");
            return null;
        }

        var option = Option(raw.Option, choice, field, errors);
        var reason = Text(raw.Reason, $"{field}.reason", MaxReasonLength, errors);
        var alternatives = new List<StackAdvicePick>();
        foreach (var (item, i) in (raw.Alternatives ?? []).Select((a, i) => (a, i)))
        {
            var at = $"{field}.alternatives[{i}]";
            var alternative = Option(item?.Option, choice, at, errors);
            if (alternative.Length > 0 && (alternative == option || alternatives.Any(a => a.Option == alternative)))
            {
                errors.Add($"{at}.option: '{alternative}' is already named in this layer.");
            }

            alternatives.Add(new StackAdvicePick(alternative, Text(item?.Reason, $"{at}.reason", MaxReasonLength, errors)));
        }

        if (alternatives.Count > MaxAlternatives)
        {
            errors.Add($"{field}.alternatives: may have at most {MaxAlternatives}.");
        }

        return new StackAdviceLayer(option, reason, alternatives);
    }

    private static string Option(string? value, StackChoice choice, string field, List<string> errors)
    {
        if (Blank(value) is not { } option)
        {
            errors.Add($"{field}.option: is required.");
            return string.Empty;
        }

        if (choice.Find(option) is null)
        {
            errors.Add($"{field}.option: '{option}' is not an option of {choice.Id} ({string.Join(", ", choice.Options.Select(o => o.Id))}).");
        }

        return option;
    }

    private static List<StackAdviceGap> Gaps(IReadOnlyList<RawGap?>? raw, List<string> errors)
    {
        var gaps = new List<StackAdviceGap>();
        foreach (var (item, i) in (raw ?? []).Select((g, i) => (g, i)))
        {
            gaps.Add(new StackAdviceGap(
                Text(item?.Part, $"uncovered[{i}].part", MaxReasonLength, errors),
                Text(item?.Note, $"uncovered[{i}].note", MaxReasonLength, errors)));
        }

        if (gaps.Count > MaxGaps)
        {
            errors.Add($"uncovered: may have at most {MaxGaps} parts.");
        }

        return gaps;
    }

    private static string Text(string? value, string field, int max, List<string> errors)
    {
        if (Blank(value) is not { } text)
        {
            errors.Add($"{field}: is required.");
            return string.Empty;
        }

        if (text.Length > max)
        {
            errors.Add($"{field}: may be at most {max} characters.");
        }

        return text;
    }

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>§4.138 rule 2: the picks pass the resolver, and no alternative is one it forbids for them.</summary>
    private static void CheckFit(Dictionary<string, StackAdviceLayer> layers, string? originModel, StackCatalog catalog, StackVcsPick vcs, List<string> errors)
    {
        var selection = Selection(id => layers[id].Option, originModel, vcs);
        var validation = StackCompatibility.Validate(selection, catalog);
        errors.AddRange(validation.InputErrors.Select(e => e.ToString()));
        errors.AddRange(validation.Violations.Select(v => $"{v.Layer}: '{v.Option}' doesn't fit ({v.Rule}: {v.Reason})."));
        if (errors.Count > 0 || StackCompatibility.Evaluate(selection, catalog) is not { IsSuccess: true } evaluated)
        {
            return;
        }

        foreach (var id in Choices)
        {
            foreach (var alternative in layers[id].Alternatives)
            {
                var option = evaluated.Value.Choice(id).Options.First(o => o.Option == alternative.Option);
                if (option.State is StackOptionState.Forbidden or StackOptionState.Invalidated)
                {
                    errors.Add($"layers.{id}.alternatives: '{alternative.Option}' doesn't fit ({string.Join("; ", option.Reasons.Select(r => $"{r.Rule}: {r.Text}"))}).");
                }
            }
        }
    }

    /// <summary>The resolver's selection of <paramref name="option"/> per choice (a <c>null</c> one isn't chosen yet).</summary>
    private static StackSelection Selection(Func<string, string?> option, string? originModel, StackVcsPick vcs) => new()
    {
        Frontend = option(StackChoices.Frontend) is { } fe ? new StackComponentPick(fe) : null,
        Backend = option(StackChoices.Backend) is { } be ? new StackComponentPick(be) : null,
        Data = option(StackChoices.Data) is { } data ? new StackDataPick(data) : null,
        Vcs = vcs,
        Deploy = new StackDeployPick(option(StackChoices.FrontendHost), option(StackChoices.BackendHost), option(StackChoices.DatabaseHost)),
        OriginModel = originModel,
    };

    // The reply's JSON shape: every member optional, so a malformed answer gives reasons, not an exception.
    private sealed class RawAdvice
    {
        public bool? Fits { get; set; }

        public string? Summary { get; set; }

        public Dictionary<string, RawLayer?>? Layers { get; set; }

        public string? OriginModel { get; set; }

        public List<RawGap?>? Uncovered { get; set; }

        public string? DifferentStack { get; set; }
    }

    private sealed class RawLayer
    {
        public string? Option { get; set; }

        public string? Reason { get; set; }

        public List<RawPick?>? Alternatives { get; set; }
    }

    private sealed class RawPick
    {
        public string? Option { get; set; }

        public string? Reason { get; set; }
    }

    private sealed class RawGap
    {
        public string? Part { get; set; }

        public string? Note { get; set; }
    }
}
