using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>
/// FR-453, FR-464 (1.0.0): how a user pack's agents, templates and versions appear to the engine. Pure.
/// <list type="bullet">
/// <item>An agent's prompt is Markdown; the engine's template (<see cref="PromptTemplate"/>) is that text under front
/// matter carrying the agent's <c>prompt_version</c>, so every agent run records the version (prompt comparison keeps
/// working). A line <c>&lt;!-- user --&gt;</c> in the prompt splits the system prompt from the user message; without one
/// the whole prompt is the user message.</item>
/// <item>An <c>agents:</c> binding needs a registered job type, unique in the pipeline (D-0.7.0-42). A user pack registers
/// no job types, so the engine gives each binding the generic user-agent job type
/// <c>user-agent.&lt;stage id&gt;.&lt;agent key&gt;</c>, replacing any the YAML wrote; every stage, whatever its agents, runs
/// on the engine's <c>stage.run</c> job and the agent stage runner (the binding's job type is only its label).</item>
/// <item>A <c>json</c> template's schema is named <c>&lt;key&gt;.schema.json</c> (the export layout of FR-462), which a
/// definition's artefact names in <c>schema:</c>.</item>
/// </list>
/// </summary>
public static class UserPackAgents
{
    /// <summary>The prefix of a user-pack binding's job type.</summary>
    public const string JobTypePrefix = "user-agent.";

    /// <summary>The suffix of a template's schema name.</summary>
    public const string SchemaSuffix = ".schema.json";

    /// <summary>The job type of a user pack's <c>agents:</c> binding <paramref name="agentKey"/> on stage
    /// <paramref name="stageId"/>.</summary>
    public static string JobTypeOf(string stageId, string agentKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(stageId);
        ArgumentException.ThrowIfNullOrEmpty(agentKey);
        return $"{JobTypePrefix}{stageId}.{agentKey}";
    }

    /// <summary>The user-agent job types <paramref name="definition"/>'s bindings carry (after
    /// <see cref="WithBindingJobTypes"/>), for the validator's catalog.</summary>
    public static IReadOnlyCollection<string> JobTypesOf(PipelineDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return [.. definition.AllStages.SelectMany(s => s.Agents).Select(b => b.JobType)
            .Where(j => !string.IsNullOrEmpty(j) && j.StartsWith(JobTypePrefix, StringComparison.Ordinal)).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>The schema name of template <paramref name="templateKey"/> (<c>brief</c> → <c>brief.schema.json</c>).</summary>
    public static string SchemaNameOf(string templateKey)
    {
        ArgumentException.ThrowIfNullOrEmpty(templateKey);
        return templateKey + SchemaSuffix;
    }

    /// <summary>
    /// The engine template source of a prompt at <paramref name="promptVersion"/>: front matter with the version, then the
    /// prompt (with a <c>&lt;!-- user --&gt;</c> line) or an empty system prompt and the prompt as the user message.
    /// </summary>
    public static string TemplateSource(string prompt, int promptVersion)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        var text = prompt.ReplaceLineEndings("\n");
        var marker = PromptTemplate.UserMarker;
        string body;
        if (text.StartsWith(marker + "\n", StringComparison.Ordinal))
        {
            body = "\n" + text;
        }
        else if (text.Contains("\n" + marker + "\n", StringComparison.Ordinal))
        {
            body = text;
        }
        else
        {
            body = "\n" + marker + "\n" + text;
        }

        return $"---\nversion: {promptVersion}\n---\n{body}";
    }

    /// <summary>
    /// <paramref name="definition"/> with every <c>agents:</c> binding's job type set to <see cref="JobTypeOf"/> its stage
    /// and key (branch stages too).
    /// </summary>
    public static PipelineDefinition WithBindingJobTypes(PipelineDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return definition with { Stages = [.. definition.Stages.Select(Assign)] };
    }

    /// <summary>
    /// FR-453: <paramref name="definition"/> with each stage <c>agent:</c> that names no <c>model</c> given its pack agent's
    /// model preference (<paramref name="models"/> by agent key; branch stages too), the engine's per-agent model
    /// (<see cref="AgentStageDefinition.Model"/>, else the project's LLM settings). A model the YAML writes wins. The
    /// compiled definition carries it, so a version pins it. (<c>agents:</c> bindings have no model in the engine.)
    /// </summary>
    public static PipelineDefinition WithAgentModels(PipelineDefinition definition, IReadOnlyDictionary<string, string?> models)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(models);
        return definition with { Stages = [.. definition.Stages.Select(s => WithModel(s, models))] };
    }

    /// <summary>
    /// FR-609 (1.1.0): <paramref name="definition"/> with the provider choices of <paramref name="agents"/> written in: every
    /// stage <c>agent:</c> and every <c>agents:</c> binding (validator, veto, judge, map and branch agents) whose pack agent
    /// has a provider and a model gets both, unless the YAML wrote another model. Agents without a provider are left as
    /// they are, so a pack whose agents have no provider choice compiles, and hashes, as before.
    /// </summary>
    public static PipelineDefinition WithAgentChoices(PipelineDefinition definition, IEnumerable<UserPackAgent> agents)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(agents);
        var choices = agents
            .Where(a => a.Provider is not null && !string.IsNullOrWhiteSpace(a.Model))
            .GroupBy(a => a.Key, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => new LlmChoice(g.First().Provider!.Value, g.First().Model!.Trim()), StringComparer.Ordinal);
        return choices.Count == 0 ? definition : definition with { Stages = [.. definition.Stages.Select(s => WithChoice(s, choices))] };
    }

    private static StageDefinition WithChoice(StageDefinition stage, IReadOnlyDictionary<string, LlmChoice> choices)
    {
        var result = stage;
        if (stage.Agent is { Provider: null } agent && choices.TryGetValue(agent.Key, out var own)
            && (agent.Model is null || string.Equals(agent.Model, own.Model, StringComparison.Ordinal)))
        {
            result = result with { Agent = agent with { Model = own.Model, Provider = own.Provider } };
        }

        if (stage.Agents.Count > 0)
        {
            result = result with
            {
                Agents = [.. stage.Agents.Select(b => b.Provider is null && choices.TryGetValue(b.Key, out var bound)
                    && (b.Model is null || string.Equals(b.Model, bound.Model, StringComparison.Ordinal))
                        ? b with { Model = bound.Model, Provider = bound.Provider }
                        : b)],
            };
        }

        return result.Parallel is { } parallel
            ? result with
            {
                Parallel = parallel with
                {
                    Branches = [.. parallel.Branches.Select(branch => (IReadOnlyList<StageDefinition>)[.. branch.Select(s => WithChoice(s, choices))])],
                },
            }
            : result;
    }

    private static StageDefinition WithModel(StageDefinition stage, IReadOnlyDictionary<string, string?> models)
    {
        var withModel = stage.Agent is { Model: null } agent && models.GetValueOrDefault(agent.Key) is { Length: > 0 } model
            ? stage with { Agent = agent with { Model = model } }
            : stage;
        return withModel.Parallel is { } parallel
            ? withModel with
            {
                Parallel = parallel with
                {
                    Branches = [.. parallel.Branches.Select(branch => (IReadOnlyList<StageDefinition>)[.. branch.Select(s => WithModel(s, models))])],
                },
            }
            : withModel;
    }

    private static StageDefinition Assign(StageDefinition stage)
    {
        var assigned = stage.Agents.Count > 0
            ? stage with { Agents = [.. stage.Agents.Select(b => string.IsNullOrEmpty(b.Key) ? b : b with { JobType = JobTypeOf(stage.Id, b.Key) })] }
            : stage;
        if (assigned.Parallel is not { } parallel)
        {
            return assigned;
        }

        return assigned with
        {
            Parallel = parallel with { Branches = [.. parallel.Branches.Select(branch => (IReadOnlyList<StageDefinition>)[.. branch.Select(Assign)])] },
        };
    }
}

/// <summary>
/// FR-464 (1.0.0): the engine pack id of a user pack version. Prompts and schemas are looked up by pack id, and a version
/// is content-addressed (§4.104), so the id is <c>user.&lt;content hash&gt;</c>: two versions with the same content share
/// it, and no official pack id (lower-case letters, digits and hyphens) can equal it.
/// </summary>
public static class UserPackIds
{
    public const string Prefix = "user.";

    /// <summary>The engine pack id of the version with <paramref name="contentHash"/>.</summary>
    public static string ForContentHash(string contentHash)
    {
        ArgumentException.ThrowIfNullOrEmpty(contentHash);
        return Prefix + contentHash;
    }

    /// <summary>Whether <paramref name="packId"/> is a user pack version's engine pack id.</summary>
    public static bool IsUserPack(string? packId) =>
        packId is { Length: > 5 } && packId.StartsWith(Prefix, StringComparison.Ordinal);
}
