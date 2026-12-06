using System.Text;
using System.Text.Json;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>
/// FR-452, §4.103 (1.0.0): a user pack's count and size limits. Over a limit is 409 <c>LIMIT_EXCEEDED</c>; the error's
/// <see cref="DomainError.Reason"/> names the limit (e.g. <c>agents</c>, <c>prompt</c>) and its message says the cap.
/// Sizes are UTF-8 bytes (1 KB = 1,024 bytes); a prompt's length is in characters.
/// </summary>
public static class PackLimits
{
    public const int MaxAgents = 30;
    public const int MaxArtifactTemplates = 50;
    public const int MaxTools = 20;
    public const int MaxRules = 60;
    public const int MaxRuleChecks = 20;
    public const int MaxRuleExamples = 20;
    public const int MaxRuleExamplesBytes = 256 * 1024;
    public const int MaxSecrets = 20;
    public const int MaxFlows = 20;
    public const int MaxPipelines = 5;
    public const int MaxNodesPerPipeline = 60;
    public const int MaxPromptCharacters = 60_000;
    public const int MaxSchemaBytes = 100 * 1024;
    public const int MaxCanvasBytes = 500 * 1024;
    public const int MaxYamlBytes = 500 * 1024;

    /// <summary>The limit names (<see cref="DomainError.Reason"/>).</summary>
    public static class Names
    {
        public const string Agents = "agents";
        public const string ArtifactTemplates = "artifacts";
        public const string Tools = "tools";
        public const string Rules = "rules";
        public const string RuleChecks = "rule_checks";
        public const string RuleExamples = "rule_examples";
        public const string Secrets = "secrets";
        public const string Flows = "flows";
        public const string Pipelines = "pipelines";
        public const string Nodes = "nodes";
        public const string Prompt = "prompt";
        public const string Schema = "schema";
        public const string Canvas = "canvas";
        public const string Yaml = "yaml";
    }

    /// <summary>§4.103: the most components of <paramref name="kind"/> a pack may hold.</summary>
    public static int MaxCount(PackComponentKind kind) => kind switch
    {
        PackComponentKind.Agent => MaxAgents,
        PackComponentKind.ArtifactTemplate => MaxArtifactTemplates,
        PackComponentKind.Tool => MaxTools,
        PackComponentKind.Rule => MaxRules,
        PackComponentKind.Flow => MaxFlows,
        PackComponentKind.Pipeline => MaxPipelines,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown component kind."),
    };

    private static string NameOf(PackComponentKind kind) => kind switch
    {
        PackComponentKind.Agent => Names.Agents,
        PackComponentKind.ArtifactTemplate => Names.ArtifactTemplates,
        PackComponentKind.Tool => Names.Tools,
        PackComponentKind.Rule => Names.Rules,
        PackComponentKind.Flow => Names.Flows,
        PackComponentKind.Pipeline => Names.Pipelines,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown component kind."),
    };

    private static string Noun(PackComponentKind kind) => kind switch
    {
        PackComponentKind.ArtifactTemplate => "artefact templates",
        _ => NameOf(kind),
    };

    /// <summary><c>null</c> when a pack holding <paramref name="currentCount"/> components of <paramref name="kind"/> may
    /// add one more, else <c>LIMIT_EXCEEDED</c>.</summary>
    public static DomainError? CheckAdd(PackComponentKind kind, int currentCount) =>
        currentCount < MaxCount(kind) ? null : Exceeded(NameOf(kind), $"A pack can have at most {MaxCount(kind)} {Noun(kind)}.");

    /// <summary><c>null</c> when a pack holding <paramref name="currentCount"/> secrets may add one more.</summary>
    public static DomainError? CheckAddSecret(int currentCount) =>
        currentCount < MaxSecrets ? null : Exceeded(Names.Secrets, $"A pack can have at most {MaxSecrets} secrets.");

    /// <summary>A prompt is at most <see cref="MaxPromptCharacters"/> characters.</summary>
    public static DomainError? CheckPrompt(string? prompt) =>
        (prompt?.Length ?? 0) <= MaxPromptCharacters
            ? null
            : Exceeded(Names.Prompt, "A prompt can be at most 60,000 characters.");

    /// <summary>A schema (artefact or tool input) is at most 100 KB.</summary>
    public static DomainError? CheckSchema(string? schema) =>
        Bytes(schema) <= MaxSchemaBytes ? null : Exceeded(Names.Schema, "A schema can be at most 100 KB.");

    /// <summary>A canvas document is at most 500 KB and has at most <see cref="MaxNodesPerPipeline"/> nodes (counted
    /// when the document is JSON with a <c>nodes</c> array; a malformed document is the validator's to report).</summary>
    public static DomainError? CheckCanvas(string? canvas)
    {
        if (Bytes(canvas) > MaxCanvasBytes)
        {
            return Exceeded(Names.Canvas, "A canvas document can be at most 500 KB.");
        }

        var nodes = CountNodes(canvas);
        return nodes > MaxNodesPerPipeline
            ? Exceeded(Names.Nodes, $"A pipeline can have at most {MaxNodesPerPipeline} nodes.")
            : null;
    }

    /// <summary>A yaml-mode pipeline's text is at most 500 KB, as a canvas document is (M92 review).</summary>
    public static DomainError? CheckYaml(string? yaml) =>
        Bytes(yaml) <= MaxYamlBytes ? null : Exceeded(Names.Yaml, "A pipeline's YAML can be at most 500 KB.");

    /// <summary>A rule has at most <see cref="MaxRuleChecks"/> checks and <see cref="MaxRuleExamples"/> examples.</summary>
    public static DomainError? CheckRule(int checks, int examples)
    {
        if (checks > MaxRuleChecks)
        {
            return Exceeded(Names.RuleChecks, $"A rule can have at most {MaxRuleChecks} checks.");
        }

        return examples > MaxRuleExamples
            ? Exceeded(Names.RuleExamples, $"A rule can have at most {MaxRuleExamples} examples.")
            : null;
    }

    /// <summary>A rule's examples are at most 256 KB in all, as JSON (M94 review): they run on every validation.</summary>
    public static DomainError? CheckRuleExamples(string? examples) =>
        Bytes(examples) <= MaxRuleExamplesBytes ? null : Exceeded(Names.RuleExamples, "A rule's examples can be at most 256 KB in all.");

    /// <summary>
    /// Every limit <paramref name="content"/> is over, in a fixed order (counts by kind, then secrets, then each
    /// component's sizes in key order). Used to check an import as a whole; rule checks are counted by PR 4's rule model.
    /// </summary>
    public static IReadOnlyList<DomainError> Check(UserPackContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var errors = new List<DomainError>();
        AddCount(errors, PackComponentKind.Agent, content.Agents.Count);
        AddCount(errors, PackComponentKind.ArtifactTemplate, content.Artifacts.Count);
        AddCount(errors, PackComponentKind.Tool, content.Tools.Count);
        AddCount(errors, PackComponentKind.Rule, content.Rules.Count);
        AddCount(errors, PackComponentKind.Flow, content.Flows.Count);
        AddCount(errors, PackComponentKind.Pipeline, content.Pipelines.Count);
        if (content.SecretNames.Count > MaxSecrets)
        {
            errors.Add(CheckAddSecret(content.SecretNames.Count)!);
        }

        foreach (var agent in content.Agents.OrderBy(a => a.Key, StringComparer.Ordinal))
        {
            Add(errors, CheckPrompt(agent.Prompt), $"agents.{agent.Key}.prompt");
        }

        foreach (var template in content.Artifacts.OrderBy(a => a.Key, StringComparer.Ordinal))
        {
            Add(errors, CheckSchema(template.Schema), $"artifacts.{template.Key}.schema");
        }

        foreach (var tool in content.Tools.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            Add(errors, CheckSchema(tool.InputSchema), $"tools.{tool.Key}.inputSchema");
        }

        foreach (var rule in content.Rules.OrderBy(r => r.Key, StringComparer.Ordinal))
        {
            Add(errors, CheckRule(0, CountArray(rule.Examples)) ?? CheckRuleExamples(rule.Examples), $"rules.{rule.Key}.examples");
        }

        foreach (var pipeline in content.Pipelines.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            Add(errors, CheckCanvas(pipeline.Canvas), $"pipelines.{pipeline.Key}.canvas");
            Add(errors, CheckYaml(pipeline.Yaml), $"pipelines.{pipeline.Key}.yaml");
        }

        return errors;
    }

    private static void AddCount(List<DomainError> errors, PackComponentKind kind, int count)
    {
        if (count > MaxCount(kind))
        {
            errors.Add(CheckAdd(kind, count)!);
        }
    }

    private static void Add(List<DomainError> errors, DomainError? error, string field)
    {
        if (error is not null)
        {
            errors.Add(error with { Field = field });
        }
    }

    private static DomainError Exceeded(string limit, string message) =>
        new(EngineErrorCodes.LimitExceeded, message) { Reason = limit };

    private static int Bytes(string? text) => text is null ? 0 : Encoding.UTF8.GetByteCount(text);

    private static int CountNodes(string? canvas)
    {
        var root = TryParse(canvas);
        return root is { ValueKind: JsonValueKind.Object } obj
            && obj.TryGetProperty("nodes", out var nodes)
            && nodes.ValueKind == JsonValueKind.Array
                ? nodes.GetArrayLength()
                : 0;
    }

    private static int CountArray(string? json) =>
        TryParse(json) is { ValueKind: JsonValueKind.Array } array ? array.GetArrayLength() : 0;

    private static JsonElement? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
