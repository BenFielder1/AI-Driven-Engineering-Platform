using System.Text.Json;
using System.Text.Json.Serialization;
using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Api.Features.Packs;

// FR-513, FR-514, FR-520 (1.0.0, M94): a user pack's rules, the rule tester and the rule catalogue.

/// <summary>
/// FR-513, FR-514: a rule problem. <c>code</c> is <c>DEF_PARSE</c>, <c>DEF_RULE_INPUT</c>, <c>FORMULA_SYNTAX</c>,
/// <c>FORMULA_UNKNOWN_NAME</c>, <c>FORMULA_LIMIT</c> or <c>RULE_EXAMPLE_FAILED</c>; <c>path</c> is where in the rule
/// (<c>checks[0].that</c>, <c>examples.untitled</c>); <c>position</c> is the zero-based character offset in that formula.
/// </summary>
public sealed record RuleDiagnosticDto(string Code, string Path, string Message, int? Position);

/// <summary>
/// FR-513: a rule. <c>definition</c> is its JSON (<c>inputs</c>, <c>checks</c>); <c>examples</c> its tests
/// (<c>[{ name, inputs, findings }]</c>, not in the snapshot or its hash). <c>diagnostics</c> are the rule's current
/// problems: a saved rule's definition is valid, so these are the examples it fails (<c>RULE_EXAMPLE_FAILED</c>), which
/// keep the pack from running or being published. <c>usedBy</c> are the keys of the pipelines that name it.
/// </summary>
public sealed record PackRuleDto(
    string Key,
    UserPackRuleType Type,
    string Title,
    JsonElement Definition,
    JsonElement Examples,
    IReadOnlyList<RuleDiagnosticDto> Diagnostics,
    IReadOnlyList<string> UsedBy,
    uint Version);

/// <summary>FR-513: a new rule (key: lower-case kebab, 2–40 characters). <c>type</c> is <c>check</c>, <c>compute</c>,
/// <c>fetch</c> or (FR-618, 1.1.0) <c>render</c>: <c>{ inputs?, let?, format: markdown | text, template }</c>.</summary>
public sealed record CreatePackRuleRequest(string? Key, UserPackRuleType Type, string? Title, JsonElement? Definition, JsonElement? Examples);

/// <summary>FR-513: replace a rule's fields; the key is the route's.</summary>
public sealed record UpdatePackRuleRequest(UserPackRuleType Type, string? Title, JsonElement? Definition, JsonElement? Examples, uint Version);

/// <summary>
/// FR-514: what to test. <c>inputs</c> are the sample values by input name (a JSON object), or <c>example</c> names one of the
/// rule's saved examples to run (its expected findings come back as <c>expected</c>). Send <c>definition</c> (and
/// <c>type</c>) to test an unsaved edit, or a rule not saved yet; otherwise the saved rule runs.
/// </summary>
public sealed record TestPackRuleRequest(JsonElement? Inputs, string? Example, UserPackRuleType? Type, JsonElement? Definition);

/// <summary>A formula error: its code (<c>FORMULA_EVAL</c>, <c>FORMULA_LIMIT</c>), message and position in the formula.</summary>
public sealed record RuleFormulaErrorDto(string Code, string Message, int? Position);

/// <summary>
/// FR-514: one formula evaluation: its path in the rule (<c>checks[0].that</c>), the item it was evaluated for
/// (<c>lines[1]</c>, or <c>null</c>), the formula, and its value (JSON; <c>null</c> with <c>truncated</c> when larger than
/// 16 KB) or its error.
/// </summary>
public sealed record RuleTraceEntryDto(string Path, string? Item, string Formula, JsonElement? Value, bool Truncated, RuleFormulaErrorDto? Error);

/// <summary>
/// FR-514: a rule test. When the rule has definition problems, <c>diagnostics</c> lists them and nothing runs. Otherwise
/// <c>findings</c> (check order, then document order), <c>output</c> (a computation's artefact; FR-618: a template rule's
/// document, as a JSON string, which the Rules page shows as its live preview; <c>null</c> for a check),
/// the <c>trace</c> of each formula (at most 500 entries), the formula <c>error</c> that stopped it, whether it stopped on a
/// bound (<c>limitHit</c>, FR-521) and the steps it took. For a saved example, <c>expected</c> are its findings and
/// <c>passed</c> whether they match; otherwise <c>passed</c> is "no findings".
/// </summary>
public sealed record PackRuleTestResultDto(
    IReadOnlyList<RuleDiagnosticDto> Diagnostics,
    IReadOnlyList<string> Findings,
    JsonElement? Output,
    IReadOnlyList<RuleTraceEntryDto> Trace,
    RuleFormulaErrorDto? Error,
    bool LimitHit,
    int Steps,
    IReadOnlyList<string>? Expected,
    bool Passed);

/// <summary>FR-520: a check parameter: its name, how it is written (<c>formula</c>, <c>name</c>, <c>unit</c>,
/// <c>flag</c>), whether it is required, whether it is evaluated per item, and what it is.</summary>
public sealed record CheckParameterDto(string Name, string Type, bool Required, bool PerItem, string Description);

/// <summary>FR-520: a check kind: its name, parameters, when it finds something, the values its message may insert, and an
/// example check (YAML) with what it finds.</summary>
public sealed record CheckKindDto(
    string Name, IReadOnlyList<CheckParameterDto> Parameters, string FindingWhen, IReadOnlyList<string> MessageValues, string Example, string ExampleFinding);

/// <summary>FR-520: a function or macro parameter.</summary>
public sealed record FormulaParameterDto(string Name, string Type, string Description, bool Optional);

/// <summary>FR-520: a catalogue function (or list macro): name, group, signature, parameters, what it returns, a description,
/// and an example formula with its result as JSON.</summary>
public sealed record FormulaFunctionDto(
    string Name,
    string Group,
    string Signature,
    IReadOnlyList<FormulaParameterDto> Parameters,
    string Returns,
    string Description,
    string Example,
    string ExampleResult);

/// <summary>FR-520: the rule catalogue: the keys every check has (<c>kind</c>, <c>id</c>, <c>when</c>, <c>message</c>), the
/// check kinds, the functions (catalogue order) and the list macros.</summary>
public sealed record RuleCatalogueDto(
    IReadOnlyList<string> CommonCheckKeys,
    IReadOnlyList<CheckKindDto> CheckKinds,
    IReadOnlyList<FormulaFunctionDto> Functions,
    IReadOnlyList<FormulaFunctionDto> Macros);

/// <summary>FR-467, FR-514: a rule's problem count on the readiness checklist (a failing example is one).</summary>
public sealed record RuleReadinessDto(string Key, string Title, int Errors);

/// <summary>FR-622 (1.1.0): whether a built-in is a check on a stage (<c>guard</c>) or a stage's handler (<c>handler</c>).</summary>
public enum PackBuiltInKindDto
{
    [JsonStringEnumMemberName("guard")]
    Guard = 0,

    [JsonStringEnumMemberName("handler")]
    Handler = 1,
}

/// <summary>FR-622 (1.1.0): an official pack's built-in: its pack, registered name, kind, title, a description of what it
/// does, the run's artifacts it reads (<c>inputs</c>, artifact keys) and the outside data providers it calls
/// (<c>providers</c>, e.g. <c>Polymarket</c>; empty when it calls none).</summary>
public sealed record PackBuiltInDto(
    string PackId,
    string Name,
    PackBuiltInKindDto Kind,
    string Title,
    string Description,
    IReadOnlyList<string> Inputs,
    IReadOnlyList<string> Providers);
