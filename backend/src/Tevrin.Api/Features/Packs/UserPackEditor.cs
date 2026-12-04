using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-452–FR-459 (1.0.0, M89): edits an engine project's own user pack. The rules are the engine's (keys and limits in
/// <see cref="PackKeys"/> and <see cref="PackLimits"/>, edits in <see cref="UserPackEdits"/>, schema validity in
/// <see cref="UserPackCompiler.SchemaProblem"/>, usage in <see cref="UserPackUsage"/>); this class loads, applies and saves.
/// A project that isn't bound to a user pack of its own is <c>PROJECT_KIND_MISMATCH</c>; a stale <c>version</c> or a
/// key already used is <c>CONFLICT</c>. Access is checked by the endpoints.
/// </summary>
internal sealed partial class UserPackEditor(TevrinDbContext db)
{
    private const string UniqueViolation = "23505";

    public async Task<Result<UserPackDto>> GetPackAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var pack = await PackOfAsync(projectId, cancellationToken);
        return pack.IsFailure ? Result.Failure<UserPackDto>(pack.Error!) : Result.Success(await ToDtoAsync(pack.Value, cancellationToken));
    }

    public async Task<Result<UserPackDto>> UpdatePackAsync(Guid projectId, UpdateUserPackRequest request, CancellationToken cancellationToken)
    {
        var pack = await PackOfAsync(projectId, cancellationToken, track: true);
        if (pack.IsFailure)
        {
            return Result.Failure<UserPackDto>(pack.Error!);
        }

        if ((UserPackEdits.CheckTitle(request.Title, PackComponentLimits.TitleMaxLength) ?? UserPackEdits.CheckText(("title", request.Title))) is { } invalid)
        {
            return Result.Failure<UserPackDto>(invalid);
        }

        Expect(pack.Value, request.Version);
        pack.Value.Title = request.Title!.Trim();
        var saved = await SaveAsync(cancellationToken);
        return saved is null ? Result.Success(await ToDtoAsync(pack.Value, cancellationToken)) : Result.Failure<UserPackDto>(saved);
    }

    // ---- agents (FR-453) ----

    public Task<Result<IReadOnlyList<PackAgentDto>>> ListAgentsAsync(Guid projectId, CancellationToken cancellationToken) =>
        ListAsync(projectId, db.PackAgents, ToDto, cancellationToken);

    public Task<Result<PackAgentDto>> GetAgentAsync(Guid projectId, string key, CancellationToken cancellationToken) =>
        GetAsync(projectId, db.PackAgents, key, ToDto, cancellationToken);

    public Task<Result<PackAgentDto>> CreateAgentAsync(Guid projectId, CreatePackAgentRequest request, CancellationToken cancellationToken) =>
        InPackTransactionAsync(() => CreateAgentCoreAsync(projectId, request, cancellationToken), cancellationToken);

    private async Task<Result<PackAgentDto>> CreateAgentCoreAsync(Guid projectId, CreatePackAgentRequest request, CancellationToken cancellationToken)
    {
        var pack = await NewComponentAsync(projectId, db.PackAgents, PackComponentKind.Agent, request.Key, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<PackAgentDto>(pack.Error!);
        }

        var agent = new PackAgent { PackId = pack.Value.Id, Key = request.Key! };
        if (await ApplyAsync(agent, request.Title, request.Description, request.Prompt, request.Model, request.Tools, cancellationToken) is { } invalid)
        {
            return Result.Failure<PackAgentDto>(invalid);
        }

        db.PackAgents.Add(agent);
        return await SavedAsync(agent, ToDto, cancellationToken);
    }

    public async Task<Result<PackAgentDto>> UpdateAgentAsync(Guid projectId, string key, UpdatePackAgentRequest request, CancellationToken cancellationToken)
    {
        var agent = await FindAsync(projectId, db.PackAgents, key, cancellationToken);
        if (agent.IsFailure)
        {
            return Result.Failure<PackAgentDto>(agent.Error!);
        }

        Expect(agent.Value, request.Version);
        return await ApplyAsync(agent.Value, request.Title, request.Description, request.Prompt, request.Model, request.Tools, cancellationToken) is { } invalid
            ? Result.Failure<PackAgentDto>(invalid)
            : await SavedAsync(agent.Value, ToDto, cancellationToken);
    }

    public Task<Result> DeleteAgentAsync(Guid projectId, string key, uint? version, CancellationToken cancellationToken) =>
        DeleteAsync(projectId, db.PackAgents, PackComponentKind.Agent, key, version, cancellationToken);

    private async Task<DomainError?> ApplyAsync(
        PackAgent agent, string? title, string? description, string? prompt, string? model, IReadOnlyList<string>? tools, CancellationToken cancellationToken)
    {
        var packTools = await db.PackTools.AsNoTracking().Where(t => t.PackId == agent.PackId).Select(t => t.Key).ToListAsync(cancellationToken);
        var error = UserPackEdits.CheckTitle(title, PackComponentLimits.TitleMaxLength)
            ?? (string.IsNullOrWhiteSpace(prompt) ? Invalid("prompt", "A prompt is required.") : PackLimits.CheckPrompt(prompt))
            ?? (model?.Trim().Length > PackComponentLimits.ModelMaxLength ? Invalid("model", $"Use at most {PackComponentLimits.ModelMaxLength} characters.") : null)
            ?? UserPackEdits.CheckAgentTools(tools ?? [], packTools)
            ?? UserPackEdits.CheckText(("title", title), ("description", description), ("prompt", prompt), ("model", model));
        if (error is not null)
        {
            return error;
        }

        // FR-453: a changed prompt raises the prompt version by one; a new agent starts at 1.
        if (db.Entry(agent).State != EntityState.Detached)
        {
            agent.PromptVersion = UserPackEdits.NextPromptVersion(agent.Prompt, agent.PromptVersion, prompt!);
        }

        agent.Title = title!.Trim();
        agent.Description = description?.Trim() ?? string.Empty;
        agent.Prompt = prompt!;
        agent.Model = string.IsNullOrWhiteSpace(model) ? null : model.Trim();
        agent.Tools = [.. tools ?? []];
        return null;
    }

    private static PackAgentDto ToDto(PackAgent a) =>
        new(a.Key, a.Title, a.Description, a.Prompt, a.PromptVersion, a.Model, a.Tools, a.RowVersion);

    // ---- artefact templates (FR-454) ----

    public Task<Result<IReadOnlyList<PackArtifactTemplateDto>>> ListArtifactsAsync(Guid projectId, CancellationToken cancellationToken) =>
        ListAsync(projectId, db.PackArtifactTemplates, ToDto, cancellationToken);

    public Task<Result<PackArtifactTemplateDto>> GetArtifactAsync(Guid projectId, string key, CancellationToken cancellationToken) =>
        GetAsync(projectId, db.PackArtifactTemplates, key, ToDto, cancellationToken);

    public Task<Result<PackArtifactTemplateDto>> CreateArtifactAsync(Guid projectId, CreatePackArtifactTemplateRequest request, CancellationToken cancellationToken) =>
        InPackTransactionAsync(() => CreateArtifactCoreAsync(projectId, request, cancellationToken), cancellationToken);

    private async Task<Result<PackArtifactTemplateDto>> CreateArtifactCoreAsync(Guid projectId, CreatePackArtifactTemplateRequest request, CancellationToken cancellationToken)
    {
        var pack = await NewComponentAsync(projectId, db.PackArtifactTemplates, PackComponentKind.ArtifactTemplate, request.Key, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<PackArtifactTemplateDto>(pack.Error!);
        }

        var template = new PackArtifactTemplate { PackId = pack.Value.Id, Key = request.Key! };
        if (Apply(template, request.Title, request.Format, request.Schema, request.Skeleton, request.Approval, request.Cascade, request.Input, request.Scope) is { } invalid)
        {
            return Result.Failure<PackArtifactTemplateDto>(invalid);
        }

        db.PackArtifactTemplates.Add(template);
        return await SavedAsync(template, ToDto, cancellationToken);
    }

    public async Task<Result<PackArtifactTemplateDto>> UpdateArtifactAsync(
        Guid projectId, string key, UpdatePackArtifactTemplateRequest request, CancellationToken cancellationToken)
    {
        var template = await FindAsync(projectId, db.PackArtifactTemplates, key, cancellationToken);
        if (template.IsFailure)
        {
            return Result.Failure<PackArtifactTemplateDto>(template.Error!);
        }

        Expect(template.Value, request.Version);
        return Apply(template.Value, request.Title, request.Format, request.Schema, request.Skeleton, request.Approval, request.Cascade, request.Input, request.Scope) is { } invalid
            ? Result.Failure<PackArtifactTemplateDto>(invalid)
            : await SavedAsync(template.Value, ToDto, cancellationToken);
    }

    public Task<Result> DeleteArtifactAsync(Guid projectId, string key, uint? version, CancellationToken cancellationToken) =>
        DeleteAsync(projectId, db.PackArtifactTemplates, PackComponentKind.ArtifactTemplate, key, version, cancellationToken);

    private static DomainError? Apply(
        PackArtifactTemplate template, string? title, UserPackArtifactFormat format, JsonElement? schemaJson, string? skeleton,
        Engine.Domain.Pipelines.ArtifactApproval approval, Engine.Domain.Pipelines.CascadeMode cascade, bool input, Engine.Domain.Pipelines.ArtifactScope scope)
    {
        var schema = JsonText(schemaJson);
        var error = UserPackEdits.CheckTitle(title, PackComponentLimits.TitleMaxLength)
            ?? UserPackEdits.CheckTemplate(format, schema is not null, skeleton is not null)
            ?? PackLimits.CheckSchema(schema)
            ?? (schema is not null && UserPackCompiler.SchemaProblem(schema) is { } problem ? Invalid("schema", problem) : null)
            ?? UserPackEdits.CheckStoredJson("schema", schema)
            ?? UserPackEdits.CheckText(("title", title), ("skeleton", skeleton));
        if (error is not null)
        {
            return error;
        }

        template.Title = title!.Trim();
        template.Format = format;
        template.Schema = schema;
        template.Skeleton = skeleton;
        template.Approval = approval;
        template.Cascade = cascade;
        template.Input = input;
        template.Scope = scope;
        return null;
    }

    private static PackArtifactTemplateDto ToDto(PackArtifactTemplate t) =>
        new(t.Key, t.Title, t.Format, JsonOf(t.Schema), t.Skeleton, t.Approval, t.Cascade, t.Input, t.Scope, t.RowVersion);

    // ---- flows (FR-458) ----

    public Task<Result<IReadOnlyList<PackFlowDto>>> ListFlowsAsync(Guid projectId, CancellationToken cancellationToken) =>
        ListAsync(projectId, db.PackFlows, ToDto, cancellationToken);

    public Task<Result<PackFlowDto>> GetFlowAsync(Guid projectId, string key, CancellationToken cancellationToken) =>
        GetAsync(projectId, db.PackFlows, key, ToDto, cancellationToken);

    public Task<Result<PackFlowDto>> CreateFlowAsync(Guid projectId, CreatePackFlowRequest request, CancellationToken cancellationToken) =>
        InPackTransactionAsync(() => CreateFlowCoreAsync(projectId, request, cancellationToken), cancellationToken);

    private async Task<Result<PackFlowDto>> CreateFlowCoreAsync(Guid projectId, CreatePackFlowRequest request, CancellationToken cancellationToken)
    {
        var pack = await NewComponentAsync(projectId, db.PackFlows, PackComponentKind.Flow, request.Key, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<PackFlowDto>(pack.Error!);
        }

        var flow = new PackFlow { PackId = pack.Value.Id, Key = request.Key! };
        if (Apply(flow, request.Title, request.Kind, request.Config) is { } invalid)
        {
            return Result.Failure<PackFlowDto>(invalid);
        }

        db.PackFlows.Add(flow);
        return await SavedAsync(flow, ToDto, cancellationToken);
    }

    public async Task<Result<PackFlowDto>> UpdateFlowAsync(Guid projectId, string key, UpdatePackFlowRequest request, CancellationToken cancellationToken)
    {
        var flow = await FindAsync(projectId, db.PackFlows, key, cancellationToken);
        if (flow.IsFailure)
        {
            return Result.Failure<PackFlowDto>(flow.Error!);
        }

        Expect(flow.Value, request.Version);
        return Apply(flow.Value, request.Title, request.Kind, request.Config) is { } invalid
            ? Result.Failure<PackFlowDto>(invalid)
            : await SavedAsync(flow.Value, ToDto, cancellationToken);
    }

    public Task<Result> DeleteFlowAsync(Guid projectId, string key, uint? version, CancellationToken cancellationToken) =>
        DeleteAsync(projectId, db.PackFlows, PackComponentKind.Flow, key, version, cancellationToken);

    private static DomainError? Apply(PackFlow flow, string? title, UserPackFlowKind kind, JsonElement? config)
    {
        var error = UserPackEdits.CheckTitle(title, PackComponentLimits.TitleMaxLength)
            ?? UserPackEdits.CheckFlowConfig(config is not { } value || value.ValueKind is JsonValueKind.Object or JsonValueKind.Undefined or JsonValueKind.Null)
            ?? UserPackEdits.CheckStoredJson("config", JsonText(config))
            ?? UserPackEdits.CheckText(("title", title));
        if (error is not null)
        {
            return error;
        }

        flow.Title = title!.Trim();
        flow.Kind = kind;
        flow.Config = JsonText(config) ?? "{}";
        return null;
    }

    private static PackFlowDto ToDto(PackFlow f) => new(f.Key, f.Title, f.Kind, JsonOf(f.Config) ?? default, f.RowVersion);

    // ---- pipelines (FR-459) ----

    public Task<Result<IReadOnlyList<UserPackPipelineDto>>> ListPipelinesAsync(Guid projectId, CancellationToken cancellationToken) =>
        ListAsync(projectId, db.PackPipelines, ToDto, cancellationToken);

    public Task<Result<UserPackPipelineDto>> GetPipelineAsync(Guid projectId, string key, CancellationToken cancellationToken) =>
        GetAsync(projectId, db.PackPipelines, key, ToDto, cancellationToken);

    public Task<Result<UserPackPipelineDto>> CreatePipelineAsync(Guid projectId, CreatePackPipelineRequest request, CancellationToken cancellationToken) =>
        InPackTransactionAsync(() => CreatePipelineCoreAsync(projectId, request, cancellationToken), cancellationToken);

    private async Task<Result<UserPackPipelineDto>> CreatePipelineCoreAsync(Guid projectId, CreatePackPipelineRequest request, CancellationToken cancellationToken)
    {
        var pack = await NewComponentAsync(projectId, db.PackPipelines, PackComponentKind.Pipeline, request.Key, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<UserPackPipelineDto>(pack.Error!);
        }

        var pipeline = new PackPipeline { PackId = pack.Value.Id, Key = request.Key! };
        if (Apply(pipeline, request.Title, request.Mode, request.Yaml) is { } invalid)
        {
            return Result.Failure<UserPackPipelineDto>(invalid);
        }

        db.PackPipelines.Add(pipeline);
        return await SavedAsync(pipeline, ToDto, cancellationToken);
    }

    public async Task<Result<UserPackPipelineDto>> UpdatePipelineAsync(Guid projectId, string key, UpdatePackPipelineRequest request, CancellationToken cancellationToken)
    {
        var pipeline = await FindAsync(projectId, db.PackPipelines, key, cancellationToken);
        if (pipeline.IsFailure)
        {
            return Result.Failure<UserPackPipelineDto>(pipeline.Error!);
        }

        Expect(pipeline.Value, request.Version);
        return Apply(pipeline.Value, request.Title, request.Mode, request.Yaml) is { } invalid
            ? Result.Failure<UserPackPipelineDto>(invalid)
            : await SavedAsync(pipeline.Value, ToDto, cancellationToken);
    }

    public Task<Result> DeletePipelineAsync(Guid projectId, string key, uint? version, CancellationToken cancellationToken) =>
        DeleteAsync(projectId, db.PackPipelines, PackComponentKind.Pipeline, key, version, cancellationToken);

    private static DomainError? Apply(PackPipeline pipeline, string? title, UserPackPipelineMode mode, string? yaml)
    {
        // M89: yaml mode only (UserPackEdits.CheckPipeline); the YAML is validated when the pack runs (FR-466).
        var error = UserPackEdits.CheckTitle(title, PackComponentLimits.TitleMaxLength) ?? UserPackEdits.CheckPipeline(mode, yaml)
            ?? UserPackEdits.CheckText(("title", title), ("yaml", yaml));
        if (error is not null)
        {
            return error;
        }

        pipeline.Title = title!.Trim();
        pipeline.Mode = mode;
        pipeline.Yaml = yaml;
        pipeline.Canvas = null;
        return null;
    }

    private static UserPackPipelineDto ToDto(PackPipeline p) => new(p.Key, p.Title, p.Mode, p.Yaml, p.RowVersion);

    private static DomainError Invalid(string field, string message) => new(ErrorCodes.Validation, message) { Field = field };

    private static string? JsonText(JsonElement? value) =>
        value is { ValueKind: not (JsonValueKind.Undefined or JsonValueKind.Null) } json ? json.GetRawText() : null;

    private static JsonElement? JsonOf(string? text)
    {
        if (text is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(text);
        return document.RootElement.Clone();
    }

    private static bool IsUniqueViolation(DbUpdateException ex) => ex.InnerException is PostgresException { SqlState: UniqueViolation };
}
