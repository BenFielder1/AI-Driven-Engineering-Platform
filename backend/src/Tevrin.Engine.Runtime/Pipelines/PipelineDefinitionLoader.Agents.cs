using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Jobs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Pipelines;

/// <summary>
/// A stage's <c>agent:</c> and its <c>agents:</c> bindings (D-0.7.0-42). FR-609 (1.1.0): each may name its own
/// <c>provider</c> with its <c>model</c>.
/// </summary>
public static partial class PipelineDefinitionLoader
{
    private sealed partial class Mapper
    {
        private AgentStageDefinition? Agent(Obj stage)
        {
            if (stage.Mapping("agent") is not { } agent)
            {
                return null;
            }

            var obj = Object(agent.Map, agent.Path, ["key", "prompt", "model", "provider", "tools", "job_type"]);
            return new AgentStageDefinition(
                obj.String("key"),
                obj.OptionalString("prompt"),
                obj.OptionalString("model"),
                obj.StringList("tools"),
                obj.OptionalString("job_type") ?? EngineJobTypes.AgentRun)
            {
                Provider = obj.Enum<LlmProvider>("provider"), // FR-609
            };
        }

        /// <summary>D-0.7.0-42: <c>agents:</c>; a binding's inputs default to the stage's (<paramref name="stageInputs"/>).
        /// A missing <c>key</c> or <c>job_type</c> is left empty for the validator to report.</summary>
        private List<AgentBindingDefinition> Bindings(Obj stage, IReadOnlyList<string> stageInputs) =>
            stage.List("agents", (node, path) =>
            {
                if (AsObject(node, path, BindingKeys) is not { } obj)
                {
                    return null;
                }

                return new AgentBindingDefinition(
                    obj.String("key"),
                    obj.String("job_type"),
                    obj.OptionalString("prompt"),
                    obj.Get("inputs") is null or YamlScalar { IsNull: true } ? [.. stageInputs] : obj.StringList("inputs"),
                    obj.OptionalString("output"),
                    obj.StringList("tools"))
                {
                    // D-0.7.0-44: the binding's own output checks.
                    Validate = Validations(obj),
                    OnInvalid = OnInvalid(obj),

                    // FR-358: the binding's own tool tier ceiling.
                    ToolPolicy = ToolPolicy(obj),

                    // FR-609: the bound agent's own model choice.
                    Model = obj.OptionalString("model"),
                    Provider = obj.Enum<LlmProvider>("provider"),
                };
            }).OfType<AgentBindingDefinition>().ToList();
    }
}
