using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Tests.Pipelines;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>
/// FR-513 (1.0.0 M94): the test pack <c>fixture-rules</c> (<c>Fixtures/fixture-rules.pipeline.yaml</c>) and its five rule
/// files, registered as an official pack registers them (<see cref="IPackRegistry.AddRule"/>), with the prompts and job
/// types its agents name (the integration tests' copy registers the same). It registers no guard: every check its
/// definition names is a rule.
/// </summary>
public sealed class FixtureRulesPack : IPipelinePack
{
    public const string PipelineId = "fixture-rules";
    public const string DefinitionName = "fixture-rules.pipeline.yaml";

    /// <summary>The rule files, by key.</summary>
    public static IReadOnlyList<string> RuleKeys { get; } = ["citations", "notes-ready", "no-hype", "spread", "settled"];

    /// <summary>The job types of the fixture's agent bindings.</summary>
    public static IReadOnlyList<string> JobTypes { get; } = ["rules.optimist", "rules.pessimist", "rules.host", "rules.guest"];

    public string Id => PipelineId;

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddDefinition(DefinitionName, Fixtures.Read(DefinitionName));
        foreach (var jobType in JobTypes)
        {
            registry.AddJobType(jobType);
        }

        registry.AddPrompt("rules.write", "---\nversion: rules.write-1\n---\nYou write scripts.\n<!-- user -->\nNotes:\n{{RESEARCH_NOTES}}\n");
        registry.AddPrompt("rules.forecast", "---\nversion: rules.forecast-1\n---\nYou forecast.\n<!-- user -->\nNotes:\n{{RESEARCH_NOTES}}\n");
        registry.AddPrompt("rules.aggregate", "---\nversion: rules.aggregate-1\n---\nYou combine forecasts.\n<!-- user -->\nForecasts:\n{{FORECAST_ALL}}\n");
        registry.AddPrompt("rules.debate", "---\nversion: rules.debate-1\n---\nYou debate the script.\n<!-- user -->\nScript: {{SCRIPT}}\nYou are the {{ROLE}}.\nSo far:\n{{TRANSCRIPT}}\n");
        foreach (var key in RuleKeys)
        {
            registry.AddRule(key + ".rule.yaml", Fixtures.Read(key + ".rule.yaml"));
        }
    }

    /// <summary>A registry of this pack alone.</summary>
    public static PipelineRegistry Registry() => new([new FixtureRulesPack()], [], []);
}
