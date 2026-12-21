using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Llm;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-452–FR-459 (1.0.0, M89): edits an engine project's own user pack. The rules are the engine's (keys and limits in
/// <see cref="PackKeys"/> and <see cref="PackLimits"/>, edits in <see cref="UserPackEdits"/>, schema validity in
/// <see cref="UserPackCompiler.SchemaProblem"/>, usage in <see cref="UserPackUsage"/>); this class loads, applies and saves.
/// A project that isn't bound to a user pack of its own is <c>PROJECT_KIND_MISMATCH</c>, except (FR-624, 1.1.0) a project
/// on an official pack: its reads show the official content, and its first saved change makes a project copy
/// (<c>UserPackEditor.Copies.cs</c>). A stale <c>version</c> or a key already used is <c>CONFLICT</c>. Access is checked by the endpoints. Tools, secrets and the tool test (FR-455–FR-457,
/// M91) are in <c>UserPackEditor.Tools.cs</c> and <c>UserPackEditor.Secrets.cs</c>; pipelines, validation and readiness
/// (FR-459, FR-460, FR-467, M92) in <c>UserPackEditor.Pipelines.cs</c>.
/// </summary>
internal sealed partial class UserPackEditor(
    TevrinDbContext db,
    Infrastructure.Security.ISecretProtectors protectors,
    Domain.Access.ICurrentUser currentUser,
    TimeProvider time,
    Engine.Runtime.Tools.HttpToolCaller toolCaller,
    Engine.Runtime.Rules.DataSourceRunner dataSources,
    DataSourceTestLimiter dataSourceTests,
    UserPackRuns runs,
    Infrastructure.Llm.ILlmProviderCatalog llmCatalog,
    OfficialPackContents officialPacks,
    Engine.Runtime.Pipelines.PipelineRegistryHost registryHost,
    Engine.Runtime.Rules.OfficialPackSecrets officialSecrets,
    ILogger<UserPackEditor> logger)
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
        ListUsedAsync(projectId, db.PackAgents, ToDto, cancellationToken);

    public Task<Result<PackAgentDto>> GetAgentAsync(Guid projectId, string key, CancellationToken cancellationToken) =>
        GetUsedAsync(projectId, db.PackAgents, key, ToDto, cancellationToken);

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
        if (await ApplyAsync(agent, request.Title, request.Description, request.Prompt, request.Model, request.Llm is { } chosen ? LlmEdit.Choose(chosen) : LlmEdit.Keep, request.Tools, cancellationToken) is { } invalid)
        {
            return Result.Failure<PackAgentDto>(invalid);
        }

        db.PackAgents.Add(agent);
        return await SavedUsedAsync(agent, ToDto, cancellationToken);
    }

    public async Task<Result<PackAgentDto>> UpdateAgentAsync(Guid projectId, string key, UpdatePackAgentRequest request, CancellationToken cancellationToken)
    {
        var agent = await FindAsync(projectId, db.PackAgents, key, cancellationToken);
        if (agent.IsFailure)
        {
            return Result.Failure<PackAgentDto>(agent.Error!);
        }

        Expect(agent.Value, request.Version);
        var llm = request.UseProjectDefault == true ? LlmEdit.ProjectDefault : request.Llm is { } chosen ? LlmEdit.Choose(chosen) : LlmEdit.Keep;
        return await ApplyAsync(agent.Value, request.Title, request.Description, request.Prompt, request.Model, llm, request.Tools, cancellationToken) is { } invalid
            ? Result.Failure<PackAgentDto>(invalid)
            : await SavedUsedAsync(agent.Value, ToDto, cancellationToken);
    }

    public Task<Result> DeleteAgentAsync(Guid projectId, string key, uint? version, CancellationToken cancellationToken) =>
        DeleteAsync(projectId, db.PackAgents, PackComponentKind.Agent, key, version, cancellationToken);

    private async Task<DomainError?> ApplyAsync(
        PackAgent agent,
        string? title,
        string? description,
        string? prompt,
        string? model,
        LlmEdit llm,
        IReadOnlyList<string>? tools,
        CancellationToken cancellationToken)
    {
        // FR-609: the LLM choice replaces the free-text model. A model alone (an older client) is kept without a provider
        // (unless unchanged); neither keeps the saved choice; useProjectDefault clears it.
        Engine.Domain.Entities.LlmProvider? provider;
        if (llm.Choice is { } chosen)
        {
            if (string.IsNullOrWhiteSpace(chosen.Model))
            {
                return new DomainError(EngineErrorCodes.Validation, "The agent is invalid.") { Details = ["llm.model: Choose a model, or use the project default."] };
            }

            if (!llmCatalog.IsEnabled(chosen.Provider))
            {
                return Domain.Projects.LlmProviderRules.Unavailable(chosen.Provider, null);
            }

            (model, provider) = (chosen.Model, chosen.Provider);
        }
        else if (llm.UseProjectDefault)
        {
            (model, provider) = (null, null);
        }
        else if (model is null)
        {
            (model, provider) = (agent.Model, agent.Provider);
        }
        else
        {
            provider = string.Equals(model.Trim(), agent.Model, StringComparison.Ordinal) ? agent.Provider : null;
        }

        var packTools = await db.PackTools.AsNoTracking().Where(t => t.PackId == agent.PackId).Select(t => t.Key).ToListAsync(cancellationToken);
        var error = UserPackComponentChecks.Agent(title, description, prompt, model, tools ?? [], packTools);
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
        agent.Provider = agent.Model is null ? null : provider;
        agent.Tools = [.. tools ?? []];
        return null;
    }

    private static PackAgentDto ToDto(PackAgent a, UserPackUsers users)
    {
        // FR-609: a saved model is matched to its provider by the catalog, or kept with a warning.
        var saved = LlmResolutionRules.Saved(a.Provider, a.Model, m => ModelCatalog.Find(m)?.Provider);
        return new(
            a.Key,
            a.Title,
            a.Description,
            a.Prompt,
            a.PromptVersion,
            a.Model,
            a.Tools,
            users.Of(PackComponentKind.Agent, a.Key),
            a.RowVersion,
            saved.Choice is { } choice ? new Projects.AgentLlmChoiceDto { Provider = choice.Provider, Model = choice.Model } : null,
            saved.Warning);
    }

    // ---- artefact templates (FR-454) ----

    public Task<Result<IReadOnlyList<PackArtifactTemplateDto>>> ListArtifactsAsync(Guid projectId, CancellationToken cancellationToken) =>
        ListUsedAsync(projectId, db.PackArtifactTemplates, ToDto, cancellationToken);

    public Task<Result<PackArtifactTemplateDto>> GetArtifactAsync(Guid projectId, string key, CancellationToken cancellationToken) =>
        GetUsedAsync(projectId, db.PackArtifactTemplates, key, ToDto, cancellationToken);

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
        return await SavedUsedAsync(template, ToDto, cancellationToken);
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
            : await SavedUsedAsync(template.Value, ToDto, cancellationToken);
    }

    public Task<Result> DeleteArtifactAsync(Guid projectId, string key, uint? version, CancellationToken cancellationToken) =>
        DeleteAsync(projectId, db.PackArtifactTemplates, PackComponentKind.ArtifactTemplate, key, version, cancellationToken);

    private static DomainError? Apply(
        PackArtifactTemplate template, string? title, UserPackArtifactFormat format, JsonElement? schemaJson, string? skeleton,
        Engine.Domain.Pipelines.ArtifactApproval approval, Engine.Domain.Pipelines.CascadeMode cascade, bool input, Engine.Domain.Pipelines.ArtifactScope scope)
    {
        var schema = JsonText(schemaJson);
        var error = UserPackComponentChecks.Template(title, format, schema, skeleton);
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

    private static PackArtifactTemplateDto ToDto(PackArtifactTemplate t, UserPackUsers users) =>
        new(t.Key, t.Title, t.Format, JsonOf(t.Schema), t.Skeleton, t.Approval, t.Cascade, t.Input, t.Scope, users.Of(PackComponentKind.ArtifactTemplate, t.Key), t.RowVersion);

    // ---- flows (FR-458) ----

    public Task<Result<IReadOnlyList<PackFlowDto>>> ListFlowsAsync(Guid projectId, CancellationToken cancellationToken) =>
        ListUsedAsync(projectId, db.PackFlows, ToDto, cancellationToken);

    public Task<Result<PackFlowDto>> GetFlowAsync(Guid projectId, string key, CancellationToken cancellationToken) =>
        GetUsedAsync(projectId, db.PackFlows, key, ToDto, cancellationToken);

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
        if (await ApplyAsync(flow, request.Title, request.Kind, request.Config, cancellationToken) is { } invalid)
        {
            return Result.Failure<PackFlowDto>(invalid);
        }

        db.PackFlows.Add(flow);
        return await SavedUsedAsync(flow, ToDto, cancellationToken);
    }

    public async Task<Result<PackFlowDto>> UpdateFlowAsync(Guid projectId, string key, UpdatePackFlowRequest request, CancellationToken cancellationToken)
    {
        var flow = await FindAsync(projectId, db.PackFlows, key, cancellationToken);
        if (flow.IsFailure)
        {
            return Result.Failure<PackFlowDto>(flow.Error!);
        }

        Expect(flow.Value, request.Version);
        return await ApplyAsync(flow.Value, request.Title, request.Kind, request.Config, cancellationToken) is { } invalid
            ? Result.Failure<PackFlowDto>(invalid)
            : await SavedUsedAsync(flow.Value, ToDto, cancellationToken);
    }

    public Task<Result> DeleteFlowAsync(Guid projectId, string key, uint? version, CancellationToken cancellationToken) =>
        DeleteAsync(projectId, db.PackFlows, PackComponentKind.Flow, key, version, cancellationToken);

    /// <summary>FR-458: a flow's settings are valid for its kind and name only the pack's own agents (400 naming the field).</summary>
    private async Task<DomainError?> ApplyAsync(PackFlow flow, string? title, UserPackFlowKind kind, JsonElement? config, CancellationToken cancellationToken)
    {
        var packAgents = await db.PackAgents.AsNoTracking().Where(a => a.PackId == flow.PackId).Select(a => a.Key).ToListAsync(cancellationToken);
        var error = UserPackEdits.CheckTitle(title, PackComponentLimits.TitleMaxLength)
            ?? UserPackEdits.CheckFlowConfig(config is not { } value || value.ValueKind is JsonValueKind.Object or JsonValueKind.Undefined or JsonValueKind.Null)
            ?? UserPackComponentChecks.Flow(title, kind, JsonText(config) ?? "{}", packAgents) switch { [var first, ..] => first, _ => null };
        if (error is not null)
        {
            return error;
        }

        flow.Title = title!.Trim();
        flow.Kind = kind;
        flow.Config = JsonText(config) ?? "{}";
        return null;
    }

    private static PackFlowDto ToDto(PackFlow f, UserPackUsers users) =>
        new(f.Key, f.Title, f.Kind, JsonOf(f.Config) ?? default, users.Of(PackComponentKind.Flow, f.Key), f.RowVersion);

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

    /// <summary>FR-609: what an agent save does with its LLM choice.</summary>
    private sealed record LlmEdit(Projects.AgentLlmChoiceDto? Choice, bool UseProjectDefault)
    {
        public static LlmEdit Keep { get; } = new(null, false);

        public static LlmEdit ProjectDefault { get; } = new(null, true);

        public static LlmEdit Choose(Projects.AgentLlmChoiceDto choice) => new(choice, false);
    }
}
