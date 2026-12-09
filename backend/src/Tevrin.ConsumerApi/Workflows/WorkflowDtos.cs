using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Platform.Consumer;
using Tevrin.Platform.Domain.Access;
using Tevrin.Platform.Domain.Packs;

namespace Tevrin.ConsumerApi.Workflows;

/// <summary>FR-491: the workflows the app has active access to.</summary>
public sealed record WorkflowListDto(IReadOnlyList<WorkflowSummaryDto> Items);

/// <summary>FR-491: a workflow the app may use: its slug, title, listing summary, whether it is an official pack, its scope
/// (<c>pack:&lt;slug&gt;</c>, to request in the token) and its latest published version.</summary>
public sealed record WorkflowSummaryDto(string Slug, string Title, string Summary, bool Official, string Scope, string? LatestVersion);

/// <summary>
/// FR-491: one version of a workflow. <c>version</c> is the one described (the latest unless <c>?version=</c> chose
/// another), <c>versions</c> the available ones, highest first. Each pipeline lists what a run needs; <c>secrets</c> are the
/// ones this app may (<c>either</c>) or must (<c>consumer</c>) provide, with the hosts each is sent to and whether this app
/// has set a value confirmed for them. No value is ever returned.
/// </summary>
public sealed record WorkflowDto(
    string Slug,
    string Title,
    string Summary,
    bool Official,
    string Scope,
    string Version,
    string LatestVersion,
    IReadOnlyList<string> Versions,
    IReadOnlyList<WorkflowPipelineDto> Pipelines,
    IReadOnlyList<WorkflowSecretDto> Secrets);

/// <summary>
/// FR-491: a pipeline of the version. <c>id</c> is what a run names (<c>&lt;slug&gt;.&lt;key&gt;</c> for a published user pack,
/// D-1.0.0-60; the pipeline id for an official pack). <c>triggers</c>: <c>manual</c>, <c>schedule</c>, <c>webhook</c>.
/// <c>approvalModes</c>: <c>strict</c>, <c>advisory</c>, <c>autonomous</c>.
/// </summary>
public sealed record WorkflowPipelineDto(
    string Id,
    string Key,
    string Title,
    IReadOnlyList<string> Triggers,
    IReadOnlyList<string> ApprovalModes,
    string? DefaultApprovalMode,
    IReadOnlyList<WorkflowInputDto> Inputs,
    IReadOnlyList<WorkflowGateDto> Gates,
    IReadOnlyList<WorkflowOutputDto> Outputs);

/// <summary>FR-491: an input artefact a run may be given: its key, title, format (<c>json</c> or <c>markdown</c>) and, for a
/// <c>json</c> one, its JSON Schema (<c>null</c> when it has none).</summary>
public sealed record WorkflowInputDto(string Key, string Title, string Format, JsonElement? Schema);

/// <summary>FR-491: a gate a run pauses at: the stage it is on, its type and description.</summary>
public sealed record WorkflowGateDto(string Stage, string StageTitle, string Type, string? Description);

/// <summary>FR-491: an artefact the pipeline produces.</summary>
public sealed record WorkflowOutputDto(string Key, string Title, string Format);

/// <summary>FR-491, FR-523: a secret this app may or must provide. <c>providedBy</c>: <c>either</c> or <c>consumer</c>.
/// <c>state</c>: <c>not_set</c>, <c>set</c> or <c>needs_confirming</c> (a value is stored but this version sends it to a
/// host the owner hasn't confirmed); <c>set</c> is <c>state == "set"</c>.</summary>
public sealed record WorkflowSecretDto(string Name, string? Description, string ProvidedBy, IReadOnlyList<string> Hosts, bool Set, string State);

/// <summary>Maps the platform's discovery models to the wire.</summary>
public static class WorkflowDtoMapper
{
    public static WorkflowSummaryDto ToDto(this ConsumerWorkflowSummary workflow)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        return new WorkflowSummaryDto(workflow.Slug, workflow.Title, workflow.Summary, workflow.Official, workflow.Scope, workflow.LatestVersion);
    }

    public static WorkflowDto ToDto(this ConsumerWorkflowDetail detail)
    {
        ArgumentNullException.ThrowIfNull(detail);
        var workflow = detail.Workflow;
        return new WorkflowDto(
            workflow.Slug,
            workflow.Title,
            workflow.Summary,
            workflow.Official,
            workflow.Scope,
            detail.Version,
            workflow.LatestVersion ?? detail.Version,
            detail.Versions,
            [.. detail.Description.Pipelines.Select(ToDto)],
            [.. detail.Secrets.Select(s => new WorkflowSecretDto(
                s.Secret.Name,
                s.Secret.Description,
                s.Secret.ProvidedBy.ToWire(),
                s.Secret.Hosts,
                s.State == ConsumerSecretState.Set,
                s.State.ToWire()))]);
    }

    private static WorkflowPipelineDto ToDto(WorkflowPipeline pipeline) => new(
        pipeline.Id,
        pipeline.Key,
        pipeline.Title,
        [.. pipeline.Triggers.Select(t => t.ToWire())],
        [.. pipeline.ApprovalModes.Select(m => m.ToWire())],
        pipeline.DefaultApprovalMode?.ToWire(),
        [.. pipeline.Inputs.Select(i => new WorkflowInputDto(i.Key, i.Title, i.Format.ToWire(), Schema(i.Schema)))],
        [.. pipeline.Gates.Select(g => new WorkflowGateDto(g.Stage, g.StageTitle, g.Type, g.Description))],
        [.. pipeline.Outputs.Select(o => new WorkflowOutputDto(o.Key, o.Title, o.Format.ToWire()))]);

    /// <summary>A stored JSON Schema as JSON (not a string), or <c>null</c> when there is none or it doesn't parse.</summary>
    private static JsonElement? Schema(string? schema)
    {
        if (string.IsNullOrWhiteSpace(schema))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(schema);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
