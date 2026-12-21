using System.Collections.Frozen;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Formulas;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>How a check parameter is written.</summary>
public enum CheckParameterType
{
    /// <summary>A formula, evaluated once per check (<see cref="CheckParameterInfo.PerItem"/> false) or once per item.</summary>
    Formula = 0,

    /// <summary>A name: the item variable (<c>as</c>).</summary>
    Name = 1,

    /// <summary><c>characters</c>, <c>words</c> or <c>items</c>.</summary>
    Unit = 2,

    /// <summary><c>true</c> or <c>false</c>.</summary>
    Flag = 3,
}

/// <summary>A check kind's parameter: its name, how it is written, whether it is required, whether it is evaluated per item
/// (with the item variable in scope) and a description.</summary>
public sealed record CheckParameterInfo(string Name, CheckParameterType Type, bool Required, bool PerItem, string Description);

/// <summary>
/// FR-512, FR-520: a check kind's metadata, the source of the check kinds in <c>GET /api/rules/catalogue</c> and
/// <c>docs/reference/rules.md</c>: its wire name, parameters, when it finds something, the values its message may insert
/// besides formulas, and an example check (YAML) with what it finds.
/// </summary>
public sealed record CheckKindInfo(
    CheckKind Kind,
    string Name,
    IReadOnlyList<CheckParameterInfo> Parameters,
    string FindingWhen,
    IReadOnlyList<string> MessageValues,
    string Example,
    string ExampleFinding);

/// <summary>FR-512, §4.119: every check kind with its parameters. Every check also has <c>kind</c>, optional <c>id</c>,
/// optional <c>when</c> and <c>message</c>.</summary>
public static class CheckKinds
{
    /// <summary>The keys every check may have besides its kind's parameters.</summary>
    public static readonly IReadOnlyList<string> CommonKeys = ["kind", "id", "when", "message"];

    /// <summary>The message value every per-item check has: the item's document path (<c>lines[1]</c>).</summary>
    public const string PathValue = "path";

    private const string OverText = "The list to check item by item (null is an empty list).";
    private const string AsText = "The name of the item inside the per-item formulas.";
    private const string WhereText = "Only items for which this is true are checked.";

    public static IReadOnlyList<CheckKindInfo> All { get; } =
    [
        new(CheckKind.Require, "require", [F("that", true, false, "The condition that must be true.")],
            "'that' isn't true", [],
            "{ id: R1, kind: require, that: 'size(plan.items) > 0', message: \"the plan has no items\" }", "R1: the plan has no items"),
        new(CheckKind.Each, "each",
            [F("over", true, false, OverText), N(true), F("where", false, true, WhereText), F("that", true, true, "The condition each item must meet.")],
            "for an item passing 'where', 'that' isn't true", [PathValue],
            "{ id: S1, kind: each, over: script.lines, as: l, where: 'l.kind == \"claim\"', that: 'size(l.factIds) > 0', message: \"{path} is a claim with no fact\" }",
            "S1: lines[1] is a claim with no fact"),
        new(CheckKind.References, "references",
            [F("over", false, false, OverText + " Optional: without it the ids are checked once."), N(false), F("where", false, true, WhereText),
                F("ids", true, true, "The ids to check (a list)."), F("in", true, true, "The valid ids (a list).")],
            "an id isn't in the valid list (one finding per missing id)", [PathValue, "id"],
            "{ id: S2, kind: references, over: script.lines, as: l, ids: l.factIds, in: 'notes.facts.map(f, f.id)', message: \"{path} cites {id}, which isn't in the research notes\" }",
            "S2: lines[0] cites f9, which isn't in the research notes"),
        new(CheckKind.Unique, "unique", [F("values", true, false, "The values that must each occur once (a list).")],
            "a value occurs more than once (one finding per value, with its count)", ["value", "count"],
            "{ id: U1, kind: unique, values: 'cv.roles.map(r, r.id)', message: \"{value} is used {count} times\" }", "U1: r2 is used 2 times"),
        new(CheckKind.QuoteInSource, "quote_in_source",
            [F("over", true, false, OverText), N(true), F("where", false, true, WhereText), F("quote", true, true, "The quote (text)."),
                F("source", true, true, "The text it must be quoted from."), F("min", false, true, "The shortest quote, in characters."),
                F("max", false, true, "The longest quote, in characters.")],
            "the normalised quote is outside the length range, or isn't in the normalised source", [PathValue, "quote", "length", "reason"],
            "{ id: N2, kind: quote_in_source, over: brief.facts, as: f, quote: f.quote, source: 'news[f.item]', min: 10, max: 500, message: \"{path}'s quote {reason}\" }",
            "N2: facts[0]'s quote isn't in the source"),
        new(CheckKind.NumbersGrounded, "numbers_grounded",
            [F("over", true, false, OverText), N(true), F("where", false, true, WhereText), F("text", true, true, "The text whose numbers must be grounded."),
                F("sources", true, true, "The texts (their numbers) or numbers that ground it (a list, or one text)."),
                new("skip_windows", CheckParameterType.Flag, false, false, "Leave lengths of time ('30-day', '3 months') out of the text's numbers."),
                new("allow_absolute", CheckParameterType.Flag, false, false, "A number also matches a source number's absolute value (2.8 matches -2.8)."),
                new("as_written", CheckParameterType.Flag, false, false, "{value} is the number as written, with its currency symbol and suffix ('45%', '£1.2m'), not its digits alone.")],
            "a number in 'text' isn't among the sources' numbers (each unsupported value once per item)", [PathValue, "value"],
            "{ id: S3, kind: numbers_grounded, over: script.lines, as: l, text: l.text, sources: '[notes.summary]', message: \"{path} states {value}, which its facts don't support\" }",
            "S3: lines[0] states 15, which its facts don't support"),
        new(CheckKind.BannedPhrases, "banned_phrases",
            [F("texts", true, false, "The texts to search (a list, or one text)."), F("phrases", true, false, "The phrases that may not occur (a list).")],
            "a phrase occurs in a text as whole words, ignoring case (one finding per text and phrase)", [PathValue, "phrase", "text"],
            "{ id: B1, kind: banned_phrases, texts: 'script.lines.map(l, l.text)', phrases: '[\"game-changer\"]', message: \"{path} says {phrase}\" }",
            "B1: [2] says game-changer"),
        new(CheckKind.Length, "length",
            [F("value", true, false, "The text or list to measure."), new("unit", CheckParameterType.Unit, true, false, "characters, words or items."),
                F("min", false, false, "The least length."), F("max", false, false, "The most length.")],
            "the length is outside the range", ["length", "min", "max"],
            "{ id: L1, kind: length, value: script.title, unit: characters, max: 60, message: \"the title is {length} characters (at most {max})\" }",
            "L1: the title is 72 characters (at most 60)"),
    ];

    private static readonly FrozenDictionary<string, CheckKindInfo> ByName = All.ToFrozenDictionary(k => k.Name, StringComparer.Ordinal);

    /// <summary>The kind written <paramref name="name"/>, or <c>null</c>.</summary>
    public static CheckKindInfo? Find(string? name) => name is null ? null : ByName.GetValueOrDefault(name);

    /// <summary>The metadata of <paramref name="kind"/>.</summary>
    public static CheckKindInfo Of(CheckKind kind) => All.First(k => k.Kind == kind);

    /// <summary>The wire names of the units.</summary>
    public static IReadOnlyList<string> Units => EnumStrings.Values<CheckUnit>();

    private static CheckParameterInfo F(string name, bool required, bool perItem, string description) =>
        new(name, CheckParameterType.Formula, required, perItem, description);

    private static CheckParameterInfo N(bool required) => new("as", CheckParameterType.Name, required, false, AsText);

    /// <summary>Whether <paramref name="name"/> may name an item variable (a formula identifier that isn't a keyword).</summary>
    internal static bool IsItemName(string name) =>
        Pipelines.DeclaredInputRules.NamePattern().IsMatch(name) && name is not ("true" or "false" or "null" or "in");

    /// <summary>The formula values each kind's messages insert besides formulas, plus the item variable.</summary>
    internal static IReadOnlyList<string> MessageNames(CheckKindInfo kind, string? itemName) =>
        itemName is null ? kind.MessageValues : [.. kind.MessageValues, itemName];

    /// <summary>A formula's text from a JSON scalar: a string as written; a number or boolean (YAML <c>min: 10</c>,
    /// <c>when: true</c>) as its JSON text.</summary>
    internal static string? FormulaText(System.Text.Json.JsonElement value) => value.ValueKind switch
    {
        System.Text.Json.JsonValueKind.String => value.GetString(),
        System.Text.Json.JsonValueKind.Number or System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False => value.GetRawText(),
        _ => null,
    };

    /// <summary>The error of a formula that must be a list.</summary>
    internal static FormulaError NotAList(string parameter, FormulaValue value) =>
        new(FormulaErrorCodes.Eval, $"'{parameter}' must be a list, not {value.KindName}");
}
