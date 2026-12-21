using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Pipelines;

/// <summary>
/// FR-509 (1.0.0, §4.120): reading declared inputs. A guard reference takes <c>inputs:</c> beside <c>guard:</c>; a handler
/// reference is <c>handler: &lt;name&gt;</c> as before, or <c>handler: { name, inputs }</c>. Each input is
/// <c>name: output | aggregate | outcomes | run | now</c>, <c>name: { artifact: &lt;key&gt;, version: current | pinned |
/// all, optional: true }</c>, <c>name: { from_runs: { pipeline, artifact, window, status, with_outcomes } }</c> or
/// <c>name: { validator_warnings: &lt;key&gt; }</c>. The validator checks names, references and places.
/// </summary>
public static partial class PipelineDefinitionLoader
{
    private sealed partial class Mapper
    {
        /// <summary>A stage's <c>inputs:</c>: artifact keys, and (FR-357) <c>{ from_runs: { pipeline, artifact, window, status } }</c>
        /// entries, each kept with its position. <c>status</c> defaults to <c>completed</c>; the rest is checked by the validator.</summary>
        private (List<string> Inputs, List<RunsInputDefinition> FromRuns) Inputs(Obj stage)
        {
            var keys = new List<string>();
            var fromRuns = new List<RunsInputDefinition>();
            var entries = stage.List("inputs", (node, path) => (Node: node, Path: path));
            for (var i = 0; i < entries.Count; i++)
            {
                var (node, path) = entries[i];
                if (node is not YamlMapping map)
                {
                    keys.Add(Text(node, path) ?? string.Empty);
                    continue;
                }

                var entry = Object(map, path, ["from_runs"]);
                if (entry.Mapping("from_runs") is not { } runs)
                {
                    if (entry.Entries.Count > 0)
                    {
                        Error(Join(path, "from_runs"), "Expected a mapping.");
                    }
                    else
                    {
                        Error(path, "An input is an artifact key or '{ from_runs: { pipeline, artifact, window } }'.");
                    }

                    continue;
                }

                fromRuns.Add(RunsInput(runs.Map, runs.Path, position: i));
            }

            return (keys, fromRuns);
        }

        /// <summary>
        /// FR-515, FR-516 (§4.120): a <c>handler</c>, or a <c>compute: &lt;key&gt;</c>, <c>fetch: &lt;key&gt;</c> or (FR-618)
        /// <c>render: &lt;key&gt;</c> rule reference (held in the handler slot, <see cref="RuleHandlers"/>), at most one of them.
        /// </summary>
        private (string? Name, DeclaredInputs? Inputs) HandlerOrRule(Obj owner)
        {
            var handler = HandlerRef(owner, "handler");
            var compute = owner.OptionalString(RuleHandlers.ComputeKey);
            var fetch = owner.OptionalString(RuleHandlers.FetchKey);
            var render = owner.OptionalString(RuleHandlers.RenderKey);
            if (new[] { handler.Name, compute, fetch, render }.Count(n => n is not null) > 1)
            {
                Error(owner.Path, "Name one of 'handler', 'compute', 'fetch' and 'render'.");
            }

            if (RuleHandlers.IsRule(handler.Name))
            {
                Error(Join(owner.Path, "handler"), "A rule is named with 'compute: <key>', 'fetch: <key>' or 'render: <key>', not 'handler:'.");
            }

            return compute is not null ? (RuleHandlers.Name(Domain.Packs.UserPackRuleType.Compute, compute), null)
                : fetch is not null ? (RuleHandlers.Name(Domain.Packs.UserPackRuleType.Fetch, fetch), null)
                : render is not null ? (RuleHandlers.Name(Domain.Packs.UserPackRuleType.Render, render), null)
                : handler;
        }

        /// <summary>A handler reference at <paramref name="key"/>: its name and declared inputs (none for the plain form).</summary>
        private (string? Name, DeclaredInputs? Inputs) HandlerRef(Obj owner, string key)
        {
            if (owner.Mapping(key, quiet: true) is not { } map)
            {
                return (owner.OptionalString(key), null);
            }

            var obj = Object(map.Map, map.Path, [DeclaredInputRules.NameKey, DeclaredInputRules.InputsKey]);
            if (obj.Get(DeclaredInputRules.NameKey) is null)
            {
                Error(Join(map.Path, DeclaredInputRules.NameKey), "'name' is required: the handler's name.");
            }

            return (obj.String(DeclaredInputRules.NameKey), InputsOf(obj));
        }

        /// <summary>The <c>inputs:</c> mapping of <paramref name="owner"/>, or <c>null</c> when it has none.</summary>
        private DeclaredInputs? InputsOf(Obj owner)
        {
            if (owner.Mapping(DeclaredInputRules.InputsKey) is not { } inputs)
            {
                return null;
            }

            var entries = new List<DeclaredInput>();
            foreach (var (keyNode, value) in Object(inputs.Map, inputs.Path, allowedKeys: null).Entries)
            {
                if (Input(keyNode, value, Join(inputs.Path, keyNode)) is { } input)
                {
                    entries.Add(input);
                }
            }

            return entries.Count == 0 ? null : new DeclaredInputs(entries); // `inputs: {}` declares none
        }

        private DeclaredInput? Input(string name, YamlNode node, string path)
        {
            if (node is YamlScalar { IsNull: false } scalar)
            {
                if (DeclaredInputRules.ScalarKind(scalar.Value) is { } kind)
                {
                    return new DeclaredInput(name, kind);
                }

                Error(path, $"'{scalar.Value}' is not an input source: use output, aggregate, outcomes, run, now, or a mapping with artifact, from_runs, validator_warnings or parse_error.");
                return null;
            }

            if (node is not YamlMapping map)
            {
                Error(path, "An input is a source name or a mapping.");
                return null;
            }

            var obj = Object(map, path, [
                DeclaredInputRules.ArtifactKey, DeclaredInputRules.VersionKey, DeclaredInputRules.OptionalKey,
                DeclaredInputRules.FromRunsKey, DeclaredInputRules.ValidatorWarningsKey, DeclaredInputRules.ParseErrorKey]);
            var sources = new[] { DeclaredInputRules.ArtifactKey, DeclaredInputRules.FromRunsKey, DeclaredInputRules.ValidatorWarningsKey, DeclaredInputRules.ParseErrorKey }
                .Where(k => obj.Get(k) is not null)
                .ToList();
            if (sources.Count != 1)
            {
                Error(path, "An input mapping needs exactly one of 'artifact', 'from_runs', 'validator_warnings' and 'parse_error'.");
                return null;
            }

            if (sources[0] != DeclaredInputRules.ArtifactKey)
            {
                foreach (var key in new[] { DeclaredInputRules.VersionKey, DeclaredInputRules.OptionalKey }.Where(k => obj.Get(k) is not null))
                {
                    Error(Join(path, key), $"'{key}' applies only to an 'artifact' input.");
                }
            }

            switch (sources[0])
            {
                case DeclaredInputRules.ArtifactKey:
                    return new DeclaredInput(name, DeclaredInputKind.Artifact)
                    {
                        Artifact = obj.String(DeclaredInputRules.ArtifactKey),
                        Version = obj.Enum<InputVersion>(DeclaredInputRules.VersionKey) ?? InputVersion.Current,
                        Optional = obj.Bool(DeclaredInputRules.OptionalKey) ?? false,
                    };
                case DeclaredInputRules.ValidatorWarningsKey:
                    return new DeclaredInput(name, DeclaredInputKind.ValidatorWarnings) { Artifact = obj.String(DeclaredInputRules.ValidatorWarningsKey) };
                case DeclaredInputRules.ParseErrorKey:
                    return new DeclaredInput(name, DeclaredInputKind.ParseError) { Artifact = obj.String(DeclaredInputRules.ParseErrorKey) };
                default:
                    return obj.Mapping(DeclaredInputRules.FromRunsKey) is { } runs
                        ? new DeclaredInput(name, DeclaredInputKind.FromRuns) { FromRuns = RunsInput(runs.Map, runs.Path, position: 0) }
                        : null;
            }
        }

        /// <summary>FR-357: <c>{ pipeline, artifact, window, status, with_outcomes }</c>, <c>status</c> defaulting to
        /// <c>completed</c>; FR-619 (1.1.0) adds <c>statuses</c> (in place of <c>status</c>), <c>anchor</c> and <c>current_only</c>. The validator
        /// checks the rest.</summary>
        private RunsInputDefinition RunsInput(YamlMapping map, string path, int position)
        {
            var obj = Object(map, path, ["pipeline", "artifact", "window", "status", "statuses", "anchor", "with_outcomes", "current_only"]);
            if (obj.Get("status") is not null && obj.Get("statuses") is not null)
            {
                Error(Join(path, "statuses"), "Write 'status' or 'statuses', not both.");
            }

            return new RunsInputDefinition(obj.String("pipeline"), obj.String("artifact"), obj.String("window"))
            {
                Status = obj.Enum<GenericRunStatus>("status") ?? GenericRunStatus.Completed,
                Position = position,
                WithOutcomes = obj.Bool("with_outcomes") ?? false,
                Statuses = obj.Get("statuses") is null ? null : obj.StringList("statuses"),
                Anchor = obj.Enum<RunsWindowAnchor>("anchor") ?? RunsWindowAnchor.Now,
                CurrentOnly = obj.Bool("current_only") ?? false,
            };
        }
    }
}
