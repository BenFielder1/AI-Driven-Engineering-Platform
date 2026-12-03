using System.Text.Json.Serialization;

namespace Tevrin.Domain.Stack;

public static partial class StackCatalogLoader
{
    // ---------- JSON as written ----------

    private sealed class RawCatalog
    {
        public string? Version { get; init; }

        public IReadOnlyList<RawLayer>? Layers { get; init; }

        public IReadOnlyList<RawChoice>? Choices { get; init; }

        public RawRules? Rules { get; init; }

        public IReadOnlyList<RawRecommendation>? Recommendations { get; init; }

        [JsonPropertyName("$schema")]
        public string? Schema { get; init; }
    }

    private sealed class RawLayer
    {
        public string? Id { get; init; }

        public string? Name { get; init; }

        public string? Description { get; init; }
    }

    private sealed class RawChoice
    {
        public string? Id { get; init; }

        public string? Layer { get; init; }

        public string? Name { get; init; }

        public IReadOnlyList<RawOption>? Options { get; init; }
    }

    private sealed class RawOption
    {
        public string? Id { get; init; }

        public string? Pack { get; init; }

        public string? Name { get; init; }

        public string? Description { get; init; }

        public IReadOnlyList<string?>? Chips { get; init; }

        public string? Mode { get; init; }

        public string? VcsHost { get; init; }

        public string? SelfManagedVcsHost { get; init; }
    }

    private sealed class RawRules
    {
        public Dictionary<string, string>? Statements { get; init; }

        public IReadOnlyList<RawConstraint>? Constraints { get; init; }

        public IReadOnlyList<RawOriginRule>? OriginModel { get; init; }

        public IReadOnlyList<RawDefault>? Defaults { get; init; }
    }

    private sealed class RawConstraint
    {
        public string? Rule { get; init; }

        public IReadOnlyList<string>? Choices { get; init; }

        public IReadOnlyList<string>? Options { get; init; }

        public string? State { get; init; }

        public IReadOnlyList<Dictionary<string, List<string>>>? When { get; init; }

        public IReadOnlyList<Dictionary<string, List<string>>>? Unless { get; init; }

        public string? Text { get; init; }
    }

    private sealed class RawOriginRule
    {
        public IReadOnlyList<Dictionary<string, List<string>>>? When { get; init; }

        public IReadOnlyList<string>? Allowed { get; init; }

        public string? Default { get; init; }

        public string? Text { get; init; }
    }

    private sealed class RawDefault
    {
        public string? Choice { get; init; }

        public string? Option { get; init; }

        public string? SameAs { get; init; }

        public IReadOnlyList<Dictionary<string, List<string>>>? When { get; init; }

        public bool? Implicit { get; init; }
    }

    private sealed class RawRecommendation
    {
        public string? Id { get; init; }

        public string? Name { get; init; }

        public Dictionary<string, List<string>>? Choices { get; init; }
    }

    private sealed class RawPack
    {
        public string? Id { get; init; }

        public string? Layer { get; init; }

        public string? Name { get; init; }

        public string? Version { get; init; }

        public RawSource? Source { get; init; }

        public IReadOnlyList<string?>? Chips { get; init; }

        public string? Description { get; init; }

        public string? DefaultPath { get; init; }

        public string? PublicEnvPrefix { get; init; }

        public string? Runtime { get; init; }

        public IReadOnlyList<RawMode>? Modes { get; init; }

        public IReadOnlyList<RawSpecSection>? SpecSections { get; init; }

        public Dictionary<string, List<string?>>? Ownership { get; init; }

        public Dictionary<string, List<string?>>? AgentSections { get; init; }

        public RawPlanRules? PlanRules { get; init; }

        public IReadOnlyList<RawProtectedPath>? ProtectedPaths { get; init; }

        public IReadOnlyList<RawGeneratedFile>? GeneratedFiles { get; init; }

        public IReadOnlyList<RawEnv>? RequiredEnv { get; init; }

        public RawReview? Review { get; init; }

        public IReadOnlyList<string?>? Gate { get; init; }

        public RawMigrate? Migrate { get; init; }

        public RawDeploy? Deploy { get; init; }

        public IReadOnlyList<RawRequiredFile>? RequiredFiles { get; init; }

        [JsonPropertyName("$schema")]
        public string? Schema { get; init; }
    }

    private sealed class RawSource
    {
        public string? Plugin { get; init; }

        public string? Version { get; init; }

        public string? Snapshot { get; init; }
    }

    private sealed class RawMode
    {
        public string? Id { get; init; }

        public string? Name { get; init; }

        public string? Description { get; init; }
    }

    private sealed class RawSpecSection
    {
        public string? Title { get; init; }

        public string? Guidance { get; init; }

        public string? When { get; init; }
    }

    private sealed class RawPlanRules
    {
        public IReadOnlyList<RawOrder>? Order { get; init; }

        public IReadOnlyList<RawExclusive>? Exclusive { get; init; }

        public IReadOnlyList<RawFileLimit>? MaxFilesPerStep { get; init; }
    }

    private sealed class RawOrder
    {
        public IReadOnlyList<string?>? Before { get; init; }

        public IReadOnlyList<string?>? After { get; init; }

        public bool? Soft { get; init; }

        public string? Reason { get; init; }
    }

    private sealed class RawExclusive
    {
        public string? Agent { get; init; }

        public IReadOnlyList<string?>? NotWithGlobs { get; init; }

        public string? Reason { get; init; }
    }

    private sealed class RawFileLimit
    {
        public string? Glob { get; init; }

        public int? Max { get; init; }
    }

    private sealed class RawProtectedPath
    {
        public string? Glob { get; init; }

        public bool? ExistingOnBase { get; init; }

        public IReadOnlyList<string?>? Except { get; init; }

        public string? Reason { get; init; }
    }

    private sealed class RawGeneratedFile
    {
        public string? Glob { get; init; }

        public string? Handling { get; init; }

        public string? CiCheck { get; init; }
    }

    private sealed class RawEnv
    {
        public string? Key { get; init; }

        public IReadOnlyList<string?>? AppliesTo { get; init; }

        public IReadOnlyList<string?>? Targets { get; init; }

        public bool? Sensitive { get; init; }

        public bool? Public { get; init; }

        public string? Description { get; init; }

        public string? When { get; init; }
    }

    private sealed class RawReview
    {
        public IReadOnlyList<RawChecklistItem>? Checklist { get; init; }

        public IReadOnlyList<string?>? Deterministic { get; init; }
    }

    private sealed class RawChecklistItem
    {
        public string? Item { get; init; }

        public string? Category { get; init; }

        public string? Severity { get; init; }
    }

    private sealed class RawLegacy
    {
        public IReadOnlyList<RawLegacyAgentKey>? AgentKeys { get; init; }

        public IReadOnlyList<RawLegacyPreset>? Presets { get; init; }
    }

    private sealed class RawLegacyAgentKey
    {
        public string? From { get; init; }

        public string? To { get; init; }

        public IReadOnlyList<RawLegacyByFiles>? ByFiles { get; init; }
    }

    private sealed class RawLegacyByFiles
    {
        public string? Glob { get; init; }

        public string? To { get; init; }
    }

    private sealed class RawLegacyPreset
    {
        public string? Id { get; init; }

        public string? Name { get; init; }

        public string? Version { get; init; }

        public IReadOnlyDictionary<string, IReadOnlyList<string>?>? Owns { get; init; }
    }

    private sealed class RawMigrate
    {
        public string? Command { get; init; }

        public bool? NeedsDirectUrl { get; init; }
    }

    private sealed class RawRequiredFile
    {
        public string? Path { get; init; }

        public IReadOnlyList<string?>? Alternatives { get; init; }

        public string? Owner { get; init; }

        public string? Folder { get; init; }

        public IReadOnlyList<string?>? Content { get; init; }
    }

    private sealed class RawDeploy
    {
        public string? Provider { get; init; }

        public IReadOnlyList<RawShape>? Shapes { get; init; }
    }

    private sealed class RawShape
    {
        public string? Id { get; init; }

        public string? Component { get; init; }

        public IReadOnlyList<string?>? Runtimes { get; init; }
    }
}
