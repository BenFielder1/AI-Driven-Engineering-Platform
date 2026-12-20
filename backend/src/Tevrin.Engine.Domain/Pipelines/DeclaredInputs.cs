using System.Text.RegularExpressions;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>FR-509, §4.120: where a declared input comes from.</summary>
public enum DeclaredInputKind
{
    /// <summary><c>output</c>: the stage's output, parsed when it is JSON.</summary>
    Output = 0,

    /// <summary><c>{ artifact: &lt;key&gt;, version?, optional? }</c>: a version (or every version) of an artifact of the run.</summary>
    Artifact = 1,

    /// <summary><c>{ from_runs: { pipeline, artifact, window, status, with_outcomes } }</c>: the FR-357 list.</summary>
    FromRuns = 2,

    /// <summary><c>aggregate</c>: the aggregating stage's branch outputs (FR-346).</summary>
    Aggregate = 3,

    /// <summary><c>outcomes</c>: the run's current declared scores (FR-395).</summary>
    Outcomes = 4,

    /// <summary><c>run</c>: <c>{ id, startedAt }</c>.</summary>
    Run = 5,

    /// <summary><c>now</c>: the engine's clock, as an ISO string.</summary>
    Now = 6,

    /// <summary><c>{ validator_warnings: &lt;artifact key&gt; }</c>: the warnings the validator agents recorded for that
    /// artifact's current version (FR-350).</summary>
    ValidatorWarnings = 7,

    /// <summary>FR-619 (1.1.0, §4.130): <c>{ parse_error: &lt;artifact key&gt; }</c>: why that artifact's current version
    /// can't be read as a JSON object (<c>"job is not valid JSON: …"</c>, <c>"… is empty."</c>, <c>"… is not a JSON
    /// object."</c>), or <c>null</c> when it can or the run has no version, so a check can report it.</summary>
    ParseError = 8,

    /// <summary>FR-620 (1.1.0): <c>{ fetch: &lt;data source key&gt; }</c>, in a computation only: the data source runs first,
    /// with the computation's inputs, and its output (parsed) is the value, so one stage fetches then computes.</summary>
    Fetch = 9,
}

/// <summary>FR-509, §4.120: which version of an artifact a <see cref="DeclaredInputKind.Artifact"/> input reads.</summary>
public enum InputVersion
{
    /// <summary>The run's current version: the newest with no variant or item index, not superseded, invalidated, rejected
    /// or corrupted, that passes the integrity check (what the host <c>*InputsSource</c> classes read).</summary>
    Current = 0,

    /// <summary>The project-scope version the run pinned at its start (FR-352).</summary>
    Pinned = 1,

    /// <summary>Every locked or superseded version, oldest first.</summary>
    All = 2,
}

/// <summary>
/// FR-509, §4.120: one named input a guard, handler or rule declares (<c>name: source</c> under <c>inputs:</c>).
/// <see cref="Artifact"/> is set for <see cref="DeclaredInputKind.Artifact"/> and
/// <see cref="DeclaredInputKind.ValidatorWarnings"/>; <see cref="FromRuns"/> for <see cref="DeclaredInputKind.FromRuns"/>.
/// Only an artifact input may be <see cref="Optional"/> (the others always have a value, possibly an empty list).
/// </summary>
public sealed record DeclaredInput(string Name, DeclaredInputKind Kind)
{
    public string? Artifact { get; init; }

    public InputVersion Version { get; init; } = InputVersion.Current;

    /// <summary><c>optional: true</c>: a missing version is <c>null</c> rather than a stage error.</summary>
    public bool Optional { get; init; }

    public RunsInputDefinition? FromRuns { get; init; }

    /// <summary>FR-620: the data source a <see cref="DeclaredInputKind.Fetch"/> input runs.</summary>
    public string? Rule { get; init; }
}

/// <summary>
/// FR-509, §4.120: an <c>inputs:</c> mapping, in declared order. It is written on a guard reference
/// (<c>{ guard: &lt;name&gt;, inputs: { … } }</c> in <c>requires</c>, <c>validate</c>, <c>veto</c>,
/// <c>conversation.stop</c> and <c>aggregate.disagreement</c>) and on a handler reference
/// (<c>handler: { name: &lt;name&gt;, inputs: { … } }</c> on a stage, <c>map</c> or <c>reduce</c>); a rule (M94/M95)
/// declares it in its own file. Absent (<c>null</c>) when not written, and then left out of the canonical JSON, so existing
/// hashes don't change.
/// </summary>
public sealed record DeclaredInputs(IReadOnlyList<DeclaredInput> Entries)
{
    /// <summary>The input named <paramref name="name"/>, or <c>null</c>.</summary>
    public DeclaredInput? Find(string name) => Entries.FirstOrDefault(e => string.Equals(e.Name, name, StringComparison.Ordinal));
}

/// <summary>FR-509: where a declaration is used, which decides the inputs the engine can supply there (<c>DEF_RULE_INPUT</c>).</summary>
public enum InputPlace
{
    Requires = 0,
    Validate = 1,
    Veto = 2,
    Stop = 3,
    Disagreement = 4,
    Handler = 5,
    MapHandler = 6,
    ReduceHandler = 7,
}

/// <summary>FR-509, §4.120: the pure rules of declared inputs: their names, wire forms and where each may be used.</summary>
public static partial class DeclaredInputRules
{
    /// <summary>The longest input list one reference may declare.</summary>
    public const int MaxInputs = 20;

    /// <summary>The wire keys of the scalar sources.</summary>
    public const string OutputSource = "output";
    public const string AggregateSource = "aggregate";
    public const string OutcomesSource = "outcomes";
    public const string RunSource = "run";
    public const string NowSource = "now";

    /// <summary>The wire keys of the mapping sources.</summary>
    public const string ArtifactKey = "artifact";
    public const string VersionKey = "version";
    public const string OptionalKey = "optional";
    public const string FromRunsKey = "from_runs";
    public const string ValidatorWarningsKey = "validator_warnings";
    public const string ParseErrorKey = "parse_error";
    public const string FetchKey = "fetch";

    /// <summary>The key a declaration is written under.</summary>
    public const string InputsKey = "inputs";

    /// <summary>The key of a handler reference's name in its mapping form.</summary>
    public const string NameKey = "name";

    /// <summary>An input name: a formula identifier (lower-case letters, digits and <c>_</c>, starting with a letter).</summary>
    [GeneratedRegex("^[a-z][a-z0-9_]{0,39}$", RegexOptions.CultureInvariant)]
    public static partial Regex NamePattern();

    /// <summary>The scalar source <paramref name="text"/> names, or <c>null</c>.</summary>
    public static DeclaredInputKind? ScalarKind(string? text) => text switch
    {
        OutputSource => DeclaredInputKind.Output,
        AggregateSource => DeclaredInputKind.Aggregate,
        OutcomesSource => DeclaredInputKind.Outcomes,
        RunSource => DeclaredInputKind.Run,
        NowSource => DeclaredInputKind.Now,
        _ => null,
    };

    /// <summary>The scalar wire form of <paramref name="kind"/>, or <c>null</c> for a mapping source.</summary>
    public static string? ScalarOf(DeclaredInputKind kind) => kind switch
    {
        DeclaredInputKind.Output => OutputSource,
        DeclaredInputKind.Aggregate => AggregateSource,
        DeclaredInputKind.Outcomes => OutcomesSource,
        DeclaredInputKind.Run => RunSource,
        DeclaredInputKind.Now => NowSource,
        _ => null,
    };

    /// <summary>
    /// Why <paramref name="input"/> can't be supplied at <paramref name="place"/> of <paramref name="stage"/>
    /// (<c>DEF_RULE_INPUT</c>), or <c>null</c> when it can: <c>output</c> exists only where an output is checked
    /// (<c>validate</c>, <c>veto</c>, <c>stop</c>, <c>aggregate.disagreement</c>), never on a <c>requires</c> (the stage
    /// hasn't run) or a handler (it produces the output); <c>aggregate</c> only on an aggregating stage; <c>version:
    /// pinned</c> only for a project-scope artifact, and <c>optional</c> only on an artifact input.
    /// </summary>
    public static string? Problem(InputPlace place, DeclaredInput input, StageDefinition stage, PipelineDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(stage);
        ArgumentNullException.ThrowIfNull(definition);
        switch (input.Kind)
        {
            case DeclaredInputKind.Output when place is InputPlace.Requires:
                return $"Input '{input.Name}' reads the stage's output, which a 'requires' check runs before.";
            case DeclaredInputKind.Output when place is InputPlace.Handler or InputPlace.MapHandler or InputPlace.ReduceHandler:
                return $"Input '{input.Name}' reads the stage's output, which the handler produces.";
            case DeclaredInputKind.Aggregate when stage.Aggregate is null:
                return $"Input '{input.Name}' reads 'aggregate', but stage '{stage.Id}' doesn't aggregate.";
            case DeclaredInputKind.Artifact when input.Version == InputVersion.Pinned
                && definition.FindArtifact(input.Artifact) is { Scope: not ArtifactScope.Project }:
                return $"Input '{input.Name}' reads the pinned version of '{input.Artifact}', which isn't 'scope: project'; only project-scope artifacts are pinned.";
            case DeclaredInputKind.Artifact when input is { Version: InputVersion.All, Optional: true }:
                return $"Input '{input.Name}' reads every version of '{input.Artifact}', an empty list when there is none, so it can't be optional.";
            case DeclaredInputKind.Fetch when place is not InputPlace.Handler:
                return $"Input '{input.Name}' runs data source '{input.Rule}', which only a computation named by a stage's 'compute:' can do.";
            default:
                return null;
        }
    }
}
