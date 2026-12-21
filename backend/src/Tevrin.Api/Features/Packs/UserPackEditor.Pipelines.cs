using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-459, FR-460, FR-467 (1.0.0, M92): a user pack's pipelines, their diagnostics and the pack's readiness. A pipeline is
/// saved in <c>canvas</c> mode with its document or in <c>yaml</c> mode with its text, valid or not; compiling is
/// <see cref="UserPackCompiler"/>'s (canvas documents through <c>CanvasCompiler</c>). Runs and publishing need zero
/// errors (<c>PACK_INVALID</c>).
/// </summary>
internal sealed partial class UserPackEditor
{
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
        if (Apply(pipeline, request.Title, request.Mode, request.Yaml, request.Canvas) is { } invalid)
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
        return Apply(pipeline.Value, request.Title, request.Mode, request.Yaml, request.Canvas) is { } invalid
            ? Result.Failure<UserPackPipelineDto>(invalid)
            : await SavedAsync(pipeline.Value, ToDto, cancellationToken);
    }

    public Task<Result> DeletePipelineAsync(Guid projectId, string key, uint? version, CancellationToken cancellationToken) =>
        DeleteAsync(projectId, db.PackPipelines, PackComponentKind.Pipeline, key, version, cancellationToken);

    /// <summary>
    /// FR-460: the diagnostics of pipeline <paramref name="key"/> as saved, or of the unsaved document or YAML in
    /// <paramref name="request"/> (the editor's live diagnostics), compiled against the pack's current components. A
    /// document over the size limits is one <c>DEF_USER_PACK_LIMIT</c> diagnostic.
    /// </summary>
    public async Task<Result<IReadOnlyList<PipelineDiagnosticDto>>> ValidatePipelineAsync(
        Guid projectId, string key, ValidatePackPipelineRequest? request, CancellationToken cancellationToken)
    {
        var row = await FindAsync(projectId, db.PackPipelines, key, cancellationToken);
        if (row.IsFailure)
        {
            return Result.Failure<IReadOnlyList<PipelineDiagnosticDto>>(row.Error!);
        }

        var saved = row.Value;
        var canvas = JsonText(request?.Canvas);
        var pipeline = canvas is not null
            ? new UserPackPipeline(saved.Key, saved.Title, UserPackPipelineMode.Canvas, canvas, null)
            : request?.Yaml is { } yaml
                ? new UserPackPipeline(saved.Key, saved.Title, UserPackPipelineMode.Yaml, null, yaml)
                : new UserPackPipeline(saved.Key, saved.Title, saved.Mode, saved.Canvas, saved.Yaml);
        var content = await ContentAsync(saved.PackId, cancellationToken);
        // FR-466: the builder compiles with the key as the pipeline id, as a draft run does (the slug applies once published);
        // FR-624: an official pack and its copy keep its pipeline ids and built-ins.
        var (_, diagnostics) = UserPackCompiler.CompilePipeline(content, pipeline, slug: null, runs.OfficialNames(_copyOf));
        return Result.Success<IReadOnlyList<PipelineDiagnosticDto>>(
            [.. diagnostics.Select(d => new PipelineDiagnosticDto(d.Code, d.Message, d.NodeId, d.EdgeId, d.Path))]);
    }

    /// <summary>FR-467: the pack's readiness, from its content and its secrets' states (never their values).</summary>
    private async Task<UserPackReadinessDto> ReadinessAsync(Guid packId, CancellationToken cancellationToken)
    {
        var content = await ContentAsync(packId, cancellationToken);
        var secrets = await db.PackSecrets.AsNoTracking()
            .Where(s => s.PackId == packId)
            .Select(s => new { s.Name, HasValue = s.ValueEncrypted != null, s.ConfirmedHosts })
            .ToListAsync(cancellationToken);
        var readiness = UserPackReadiness.Of(
            content, [.. secrets.Select(s => new PackSecretState(s.Name, s.HasValue, s.ConfirmedHosts))], runs.OfficialNames(_copyOf), cancellationToken);
        return new UserPackReadinessDto(
            [.. readiness.Pipelines.Select(p => new PipelineReadinessDto(p.Key, p.Title, p.Mode, p.Errors, p.Warnings))],
            [.. readiness.UnusedComponents.Select(ToDto)],
            readiness.MissingSecrets,
            [.. readiness.UnconfirmedSecretHosts.Select(u => new UnconfirmedSecretHostsDto(u.Name, u.Hosts))],
            readiness.CanRun,
            readiness.CanPublish,
            [.. readiness.Rules.Select(r => new RuleReadinessDto(r.Key, r.Title, r.Errors))]);
    }

    private static DomainError? Apply(PackPipeline pipeline, string? title, UserPackPipelineMode mode, string? yaml, JsonElement? canvasJson)
    {
        // FR-459: the mode's content is required and storable; whether it compiles is the validate endpoint's (FR-460).
        var canvas = mode == UserPackPipelineMode.Canvas ? JsonText(canvasJson) : null;
        var error = UserPackComponentChecks.Pipeline(title, mode, yaml, canvas);
        if (error is not null)
        {
            return error;
        }

        pipeline.Title = title!.Trim();
        pipeline.Mode = mode;
        pipeline.Yaml = mode == UserPackPipelineMode.Yaml ? yaml : null;
        pipeline.Canvas = canvas;
        return null;
    }

    private static UserPackPipelineDto ToDto(PackPipeline p) => new(p.Key, p.Title, p.Mode, p.Yaml, JsonOf(p.Canvas), p.RowVersion);
}
