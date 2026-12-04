using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>
/// §4.103 (1.0.0): a component key in use by a pipeline can't be deleted. Which of a pack's <c>yaml</c> pipelines use an
/// agent (a stage's or binding's key or prompt) or an artefact template (a declared artefact); a pipeline that doesn't
/// parse uses nothing. Flows are placed only on the canvas (M92), so no YAML pipeline uses one.
/// </summary>
public static class UserPackUsage
{
    /// <summary>The keys of the pipelines that use component <paramref name="key"/> of <paramref name="kind"/>, in key order.</summary>
    public static IReadOnlyList<string> PipelinesUsing(UserPackContent content, PackComponentKind kind, string key)
    {
        ArgumentNullException.ThrowIfNull(content);
        ArgumentNullException.ThrowIfNull(key);
        var users = new List<string>();
        foreach (var pipeline in content.Pipelines.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            if (pipeline.Mode != UserPackPipelineMode.Yaml || string.IsNullOrWhiteSpace(pipeline.Yaml)
                || PipelineDefinitionLoader.Parse(pipeline.Yaml).Definition is not { } definition)
            {
                continue;
            }

            var uses = kind switch
            {
                PackComponentKind.Agent => definition.AllStages.Any(s =>
                    (s.Agent is { } agent && (agent.Key == key || agent.Prompt == key))
                    || s.Agents.Any(b => b.Key == key || b.Prompt == key)),
                PackComponentKind.ArtifactTemplate => definition.Artifacts.Any(a => a.Key == key),
                PackComponentKind.Tool => definition.AllStages.Any(s =>
                    (s.Agent?.Tools.Contains(key) ?? false) || s.Agents.Any(b => b.Tools.Contains(key))),
                _ => false,
            };
            if (uses)
            {
                users.Add(pipeline.Key);
            }
        }

        return users;
    }
}
