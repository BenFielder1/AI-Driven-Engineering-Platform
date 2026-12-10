using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Platform.Domain.Access;

namespace Tevrin.Platform.Domain.Packs;

/// <summary>An artefact a pipeline produces (not an input): its key, title and format.</summary>
public sealed record WorkflowOutput(string Key, string Title, ArtifactFormat Format);

/// <summary>
/// FR-491: one pipeline of a workflow version as an app discovers it: its public id (<c>&lt;slug&gt;.&lt;key&gt;</c> for a user
/// pack, D-1.0.0-60; the registered id for an official pack), title, triggers, approval modes (with the default), the
/// inputs with their JSON Schemas, the gates with their descriptions, and the artefacts it produces.
/// </summary>
public sealed record WorkflowPipeline(
    string Id,
    string Key,
    string Title,
    IReadOnlyList<TriggerKind> Triggers,
    IReadOnlyList<ApprovalMode> ApprovalModes,
    ApprovalMode? DefaultApprovalMode,
    IReadOnlyList<ListingInput> Inputs,
    IReadOnlyList<ListingGate> Gates,
    IReadOnlyList<WorkflowOutput> Outputs);

/// <summary>FR-491, FR-523: what one version of a workflow offers an app: its pipelines and the secrets an app may or must
/// provide (<c>either</c>, <c>consumer</c>) with the hosts each is sent to. Never a value.</summary>
public sealed record WorkflowDescription(string Scope, IReadOnlyList<WorkflowPipeline> Pipelines, IReadOnlyList<ListingSecret> ConsumerSecrets);

/// <summary>
/// FR-491 (1.0.0, M103): the consumer API's description of a workflow version, pure. The listing's derivation
/// (<see cref="PackListingDetail"/>, FR-480) supplies the inputs, gates and secrets, so the marketplace and the API never
/// disagree; this adds what an app needs to start a run (triggers, approval modes, outputs) and keeps only the secrets an
/// app provides (a <c>publisher</c> secret is the publisher's business).
/// </summary>
public static class WorkflowDescriptions
{
    /// <param name="slug">The pack's slug (its scope is <c>pack:&lt;slug&gt;</c>).</param>
    /// <param name="official">An official pack keeps its registered pipeline ids (FR-484); a user pack's are
    /// <c>&lt;slug&gt;.&lt;key&gt;</c> (D-1.0.0-60).</param>
    /// <param name="pipelines">The version's pipelines.</param>
    /// <param name="schemas">The version's <c>json</c> templates' schemas, by schema name.</param>
    /// <param name="tools">The version's HTTP tools (none for an official pack).</param>
    /// <param name="rules">The version's rules (only data sources call hosts).</param>
    /// <param name="secrets">The version's declared secrets.</param>
    public static WorkflowDescription Build(
        string slug,
        bool official,
        IReadOnlyCollection<PipelineDefinition> pipelines,
        IReadOnlyDictionary<string, string> schemas,
        IEnumerable<UserPackTool> tools,
        IEnumerable<RuleDefinition> rules,
        IEnumerable<UserPackSecret> secrets)
    {
        ArgumentNullException.ThrowIfNull(pipelines);
        var detail = PackListingDetail.Build(slug, pipelines, schemas, tools, rules, secrets);
        var byKey = pipelines.ToDictionary(p => p.Pipeline, StringComparer.Ordinal);
        var described = detail.Pipelines.Select(listed =>
        {
            var definition = byKey[listed.Key];
            return new WorkflowPipeline(
                official ? listed.Key : listed.Id,
                listed.Key,
                listed.Title,
                [.. definition.DeclaredTriggers.Select(t => t.Kind).Distinct()],
                definition.ApprovalModes,
                definition.DefaultApprovalMode,
                listed.Inputs,
                listed.Gates,
                [.. definition.Artifacts.Where(a => !a.Input).OrderBy(a => a.Key, StringComparer.Ordinal)
                    .Select(a => new WorkflowOutput(a.Key, a.Title, a.Format))]);
        }).ToList();

        return new WorkflowDescription(
            ScopeRequestRules.PackScope(slug),
            described,
            [.. detail.Secrets.Where(s => s.ProvidedBy != UserPackSecretProvider.Publisher)]);
    }
}
