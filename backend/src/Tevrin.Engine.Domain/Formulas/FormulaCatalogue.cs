using System.Collections.Frozen;

namespace Tevrin.Engine.Domain.Formulas;

/// <summary>A parameter of a catalogue function: its name, type (<c>number</c>, <c>string</c>, <c>list</c>, <c>map</c>,
/// <c>any</c>, …), a description, and whether it may be left out.</summary>
public sealed record FormulaParameterInfo(string Name, string Type, string Description, bool Optional = false);

/// <summary>
/// FR-511, FR-520: a catalogue function's (or macro's) metadata, the source of <c>GET /api/rules/catalogue</c> and
/// <c>docs/reference/rules.md</c>: name, group (<c>Numbers</c>, <c>Lists and maps</c>, <c>Text</c>, <c>Dates</c>,
/// <c>JSON</c>, <c>Macros</c>), signature, parameters, what it returns, a description, and an example formula with its result
/// as JSON. Every example is evaluated by the tests, so the docs can't drift from the code.
/// </summary>
public sealed record FormulaFunctionInfo(
    string Name,
    string Group,
    string Signature,
    IReadOnlyList<FormulaParameterInfo> Parameters,
    string Returns,
    string Description,
    string Example,
    string ExampleResult);

/// <summary>The body of a catalogue function.</summary>
internal delegate FormulaValue FormulaFunctionBody(FunctionCall call);

/// <summary>A catalogue function: its metadata, how many arguments it takes, and its body.</summary>
internal sealed record FormulaFunction(FormulaFunctionInfo Info, int MinArguments, int MaxArguments, FormulaFunctionBody Body);

/// <summary>
/// FR-511, §4.118: the built-in functions, the only ones a formula can call. A name that isn't here is
/// <c>FORMULA_UNKNOWN_NAME</c> when the rule is saved. Behaviour is fixed once released: a different behaviour is a new name.
/// </summary>
public static class FormulaCatalogue
{
    public const string NumbersGroup = "Numbers";
    public const string ListsGroup = "Lists and maps";
    public const string TextGroup = "Text";
    public const string DatesGroup = "Dates";
    public const string JsonGroup = "JSON";
    public const string MacrosGroup = "Macros";

    // Declared before the members built from it (static initialisers run in text order).
    private static readonly FormulaFunction[] All =
        [.. CatalogueNumbers.Functions(), .. CatalogueLists.Functions(), .. CatalogueText.Functions(), .. CatalogueDates.Functions()];

    private static readonly FrozenDictionary<string, FormulaFunction> ByName =
        All.ToFrozenDictionary(f => f.Info.Name, StringComparer.Ordinal);

    /// <summary>Every function, in catalogue order (group, then the order of §4.118).</summary>
    public static IReadOnlyList<FormulaFunctionInfo> Functions { get; } = [.. All.Select(f => f.Info)];

    /// <summary>The list macros, written <c>list.macro(x, expr)</c>.</summary>
    public static IReadOnlyList<FormulaFunctionInfo> Macros { get; } =
    [
        Macro("all", "condition", "Whether the condition is true for every item (true for an empty list).",
            "[1, 2, 3].all(x, x > 0)", "true"),
        Macro("exists", "condition", "Whether the condition is true for at least one item.",
            "[1, 2, 3].exists(x, x > 2)", "true"),
        Macro("map", "expression", "The expression's value for each item, in order.",
            "[1, 2, 3].map(x, x * 10)", "[10,20,30]"),
        Macro("filter", "condition", "The items for which the condition is true, in order.",
            "[1, 2, 3].filter(x, x != 2)", "[1,3]"),
    ];

    /// <summary>Whether <paramref name="name"/> is a catalogue function.</summary>
    public static bool IsFunction(string name) => ByName.ContainsKey(name);

    internal static FormulaFunction? Find(string name) => ByName.GetValueOrDefault(name);

    private static FormulaFunctionInfo Macro(string name, string bodyKind, string description, string example, string result) =>
        new(
            name,
            MacrosGroup,
            $"list.{name}(x, {bodyKind})",
            [
                new("list", "list", "The list to go through; anything else is FORMULA_EVAL."),
                new("x", "name", "The name each item has inside the " + bodyKind + "."),
                new(bodyKind, bodyKind == "condition" ? "boolean" : "any", "Evaluated once per item."),
            ],
            name is "all" or "exists" ? "boolean" : "list",
            description,
            example,
            result);
}

/// <summary>Helpers to declare a catalogue function compactly.</summary>
internal static class Def
{
    public static FormulaParameterInfo P(string name, string type, string description, bool optional = false) =>
        new(name, type, description, optional);

    public static FormulaFunction F(
        string group,
        string name,
        string signature,
        FormulaParameterInfo[] parameters,
        string returns,
        string description,
        (string Formula, string Result) example,
        FormulaFunctionBody body) =>
        new(
            new FormulaFunctionInfo(name, group, signature, parameters, returns, description, example.Formula, example.Result),
            parameters.Count(p => !p.Optional),
            parameters.Length,
            body);
}
