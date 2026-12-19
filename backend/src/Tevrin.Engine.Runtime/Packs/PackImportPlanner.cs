using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Packs.Canvas;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>FR-462: a component by kind and key.</summary>
public sealed record PackComponentRef(PackComponentKind Kind, string Key);

/// <summary>
/// FR-462: what importing an upload into a pack would do. <see cref="Problems"/> are the upload's (400
/// <c>IMPORT_INVALID</c>); <see cref="LimitErrors"/> the pack counts it would exceed (409 <c>LIMIT_EXCEEDED</c>);
/// otherwise <see cref="Merged"/> is the pack after the import, adding <see cref="Added"/> and replacing
/// <see cref="Replaced"/> (which needs the user's confirmation).
/// </summary>
public sealed record PackImportPlan(
    IReadOnlyList<PackImportProblem> Problems,
    IReadOnlyList<DomainError> LimitErrors,
    IReadOnlyList<PackComponentRef> Added,
    IReadOnlyList<PackComponentRef> Replaced,
    UserPackContent Merged)
{
    public bool IsValid => Problems.Count == 0 && LimitErrors.Count == 0;
}

/// <summary>
/// FR-453, FR-454, FR-455, FR-458, FR-462 (1.0.0): plans an import into a pack's current content. Pure. A component whose key the
/// pack already has replaces it; any other is added. Each imported component is checked as the editor checks a save
/// (<see cref="UserPackComponentChecks"/>) against the pack as it would be, so an agent may name a tool and a flow an agent
/// that the same upload adds. Prompt versions (FR-453): a new agent takes the file's <c>prompt_version</c> (default 1), so
/// an exported pack imports with the same snapshot hash; a replaced agent whose prompt changed goes up by one (or to the
/// file's, when higher), and one whose prompt didn't keeps its version. A template from a schema file alone keeps a
/// replaced template's settings (or, when new, is titled by the schema's <c>title</c> and defaults to approval
/// <c>required</c>, cascade <c>downstream</c>, scope <c>run</c>); a manifest entry gives all of a template's settings, with
/// the schema from the same upload. Counts over a limit are <see cref="PackImportPlan.LimitErrors"/>.
/// </summary>
public static class PackImportPlanner
{
    public static PackImportPlan Plan(UserPackContent existing, PackImport import, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(import);
        var problems = new List<PackImportProblem>(import.Problems);
        if (import.IsEmpty && problems.Count == 0)
        {
            problems.Add(new PackImportProblem(string.Empty, "The upload has no agents, artefact templates, tools, rules, flows or pipelines."));
        }

        var added = new List<PackComponentRef>();
        var replaced = new List<PackComponentRef>();

        var agents = Merge(existing.Agents, a => a.Key, import.Agents, i => i.Key, PackComponentKind.Agent, added, replaced, (i, old) => Agent(i, old));
        var templates = Merge(existing.Artifacts, a => a.Key, import.Templates, i => i.Key, PackComponentKind.ArtifactTemplate, added, replaced, Template);
        var tools = Merge(existing.Tools, t => t.Key, import.Tools, i => i.Key, PackComponentKind.Tool, added, replaced,
            (i, _) => new UserPackTool(i.Key, i.Title.Trim(), i.Description.Trim(), i.InputSchema, i.Method, i.Url, i.Headers, i.Tier ?? MinimumTier(i.Method)));
        var rules = Merge(existing.Rules, r => r.Key, import.Rules, i => i.Key, PackComponentKind.Rule, added, replaced,
            (i, _) => new UserPackRule(i.Key, i.Type, i.Title.Trim(), i.Definition, i.Examples ?? "[]"));
        var flows = Merge(existing.Flows, f => f.Key, import.Flows, i => i.Key, PackComponentKind.Flow, added, replaced,
            (i, _) => new UserPackFlow(i.Key, i.Title.Trim(), i.Kind, i.Config));
        var components = existing with { Agents = agents, Artifacts = templates, Tools = tools, Rules = rules, Flows = flows };
        var pipelines = Merge(existing.Pipelines, p => p.Key, import.Pipelines, i => i.Key, PackComponentKind.Pipeline, added, replaced,
            (i, old) => i.Canvas is { } canvas
                ? new UserPackPipeline(i.Key, (string.IsNullOrWhiteSpace(i.Title) ? old?.Title ?? i.Key : i.Title).Trim(), UserPackPipelineMode.Canvas, canvas, null)
                : Pipeline(components, i.Key, (string.IsNullOrWhiteSpace(i.Title) ? old?.Title ?? i.Key : i.Title).Trim(), i.Yaml));
        // FR-522 (M101): the upload's secret declarations replace same-name ones (values are kept by the host).
        var imported = import.Secrets.Select(s => s.Name).ToHashSet(StringComparer.Ordinal);
        var merged = existing with
        {
            Agents = agents,
            Artifacts = templates,
            Tools = tools,
            Rules = rules,
            Flows = flows,
            Pipelines = pipelines,
            Secrets = [.. existing.Secrets.Where(s => !imported.Contains(s.Name)), .. import.Secrets],
            SecretNames = [.. existing.SecretNames.Union(imported, StringComparer.Ordinal).Order(StringComparer.Ordinal)],
        };

        var toolKeys = merged.Tools.Select(t => t.Key).ToList();
        var agentKeys = merged.Agents.Select(a => a.Key).ToList();
        foreach (var agent in import.Agents)
        {
            Add(problems, agent.Path, UserPackComponentChecks.Agent(agent.Title, agent.Description, agent.Prompt, agent.Model, agent.Tools, toolKeys));
        }

        foreach (var template in import.Templates)
        {
            var t = merged.Artifacts.First(a => a.Key == template.Key);
            Add(problems, template.Path, UserPackComponentChecks.Template(t.Title, t.Format, t.Schema, t.Skeleton));
        }

        foreach (var tool in import.Tools)
        {
            var t = merged.Tools.First(x => x.Key == tool.Key);
            foreach (var error in UserPackComponentChecks.Tool(t.Title, t.Description, t.InputSchema, t.Method, t.Url, t.Headers, t.Tier))
            {
                Add(problems, tool.Path, error);
            }
        }

        // FR-513: a rule is checked as a save checks it: a definition problem is an import problem, a failing example isn't.
        foreach (var rule in import.Rules)
        {
            foreach (var error in UserPackRules.Check(rule.Key, rule.Title, rule.Type, rule.Definition, rule.Examples, cancellationToken))
            {
                Add(problems, rule.Path, error);
            }
        }

        foreach (var flow in import.Flows)
        {
            foreach (var error in UserPackComponentChecks.Flow(flow.Title, flow.Kind, flow.Config, agentKeys))
            {
                Add(problems, flow.Path, error);
            }
        }

        foreach (var pipeline in import.Pipelines)
        {
            var p = merged.Pipelines.First(x => x.Key == pipeline.Key);
            Add(problems, pipeline.Path, UserPackComponentChecks.Pipeline(p.Title, p.Mode, p.Yaml, p.Canvas));
        }

        var limits = new List<DomainError>();
        foreach (var (kind, before, after) in new[]
        {
            (PackComponentKind.Agent, existing.Agents.Count, merged.Agents.Count),
            (PackComponentKind.ArtifactTemplate, existing.Artifacts.Count, merged.Artifacts.Count),
            (PackComponentKind.Tool, existing.Tools.Count, merged.Tools.Count),
            (PackComponentKind.Rule, existing.Rules.Count, merged.Rules.Count),
            (PackComponentKind.Flow, existing.Flows.Count, merged.Flows.Count),
            (PackComponentKind.Pipeline, existing.Pipelines.Count, merged.Pipelines.Count),
        })
        {
            if (after > before && PackLimits.CheckAdd(kind, after - 1) is { } limit)
            {
                limits.Add(limit);
            }
        }

        return new PackImportPlan(problems, limits, added, replaced, merged);
    }

    /// <summary>
    /// FR-459: an imported pipeline opens in <c>canvas</c> mode when the canvas can express it exactly (its layout compiles
    /// back to the same definition, <see cref="CanvasExpressibility.ToCanvas"/>), else in <c>yaml</c> mode with its text.
    /// </summary>
    public static UserPackPipeline Pipeline(UserPackContent components, string key, string title, string yaml)
    {
        ArgumentNullException.ThrowIfNull(components);
        ArgumentNullException.ThrowIfNull(yaml);
        var definition = UserPackCompiler.ParseYaml(components, yaml);
        return definition is not null && CanvasExpressibility.ToCanvas(definition, components, title) is { } document
            ? new UserPackPipeline(key, title, UserPackPipelineMode.Canvas, CanvasDocumentWriter.Write(document), null)
            : new UserPackPipeline(key, title, UserPackPipelineMode.Yaml, null, yaml);
    }

    /// <summary>FR-462: the components the plan replaces, as <c>"&lt;kind&gt; &lt;key&gt;"</c> lines for a confirmation.</summary>
    public static IReadOnlyList<string> Describe(IEnumerable<PackComponentRef> components) =>
        [.. components.Select(c => $"{Noun(c.Kind)} {c.Key}")];

    /// <summary>The wire name of a component kind (<c>agent</c>, <c>artifact</c>, <c>tool</c>, <c>rule</c>, <c>flow</c>,
    /// <c>pipeline</c>).</summary>
    public static string Noun(PackComponentKind kind) => kind switch
    {
        PackComponentKind.Agent => "agent",
        PackComponentKind.ArtifactTemplate => "artifact",
        PackComponentKind.Tool => "tool",
        PackComponentKind.Rule => "rule",
        PackComponentKind.Flow => "flow",
        _ => "pipeline",
    };

    /// <summary>§4.107: a tool's tier when the file gives none (the method's minimum; an unknown method is the save check's).</summary>
    private static ToolTier MinimumTier(string method) =>
        HttpToolRules.Methods.Contains(method, StringComparer.Ordinal) ? HttpToolRules.MinimumTier(method) : ToolTier.Write;

    private static UserPackAgent Agent(ImportedAgent i, UserPackAgent? old)
    {
        var version = old is null
            ? i.PromptVersion ?? 1
            : UserPackEdits.NextPromptVersion(old.Prompt, old.PromptVersion, i.Prompt) is var next && next != old.PromptVersion
                ? Math.Max(next, i.PromptVersion ?? 0)
                : old.PromptVersion;
        var model = string.IsNullOrWhiteSpace(i.Model) ? null : i.Model.Trim();
        return new UserPackAgent(i.Key, i.Title.Trim(), i.Description.Trim(), i.Prompt, version, model, i.Tools) { Provider = model is null ? null : i.Provider };
    }

    private static UserPackArtifactTemplate Template(ImportedTemplate i, UserPackArtifactTemplate? old)
    {
        if (i.Meta is { } meta)
        {
            return new UserPackArtifactTemplate(i.Key, meta.Title.Trim(), meta.Format, i.Schema, meta.Skeleton, meta.Approval, meta.Cascade, meta.Input, meta.Scope);
        }

        return old is null
            ? new UserPackArtifactTemplate(
                i.Key, string.IsNullOrWhiteSpace(i.SchemaTitle) ? i.Key : i.SchemaTitle.Trim(), UserPackArtifactFormat.Json, i.Schema, null,
                ArtifactApproval.Required, CascadeMode.Downstream, false, ArtifactScope.Run)
            : old with { Format = UserPackArtifactFormat.Json, Schema = i.Schema, Skeleton = null };
    }

    private static List<T> Merge<T, TImported>(
        IReadOnlyList<T> existing,
        Func<T, string> keyOf,
        IReadOnlyList<TImported> imported,
        Func<TImported, string> importedKeyOf,
        PackComponentKind kind,
        List<PackComponentRef> added,
        List<PackComponentRef> replaced,
        Func<TImported, T?, T> build)
        where T : class
    {
        var merged = existing.ToDictionary(keyOf, StringComparer.Ordinal);
        foreach (var item in imported)
        {
            var key = importedKeyOf(item);
            var old = merged.GetValueOrDefault(key);
            (old is null ? added : replaced).Add(new PackComponentRef(kind, key));
            merged[key] = build(item, old);
        }

        return [.. merged.Values.OrderBy(keyOf, StringComparer.Ordinal)];
    }

    private static void Add(List<PackImportProblem> problems, string path, DomainError? error)
    {
        if (error is not null)
        {
            problems.Add(new PackImportProblem(path, error.Field is { Length: > 0 } field ? $"{field}: {error.Message}" : error.Message));
        }
    }
}
