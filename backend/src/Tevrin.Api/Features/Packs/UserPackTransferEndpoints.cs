using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Engine.Runtime.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-462 (1.0.0 M90): <c>POST …/pack/import</c> (Contributor+) and <c>GET …/pack/export</c> (Viewer+), §6. Import takes
/// <c>multipart/form-data</c>: one pack <c>.zip</c>, or one or more single pack files (<c>&lt;key&gt;.md</c>,
/// <c>&lt;key&gt;.schema.json</c>, <c>&lt;key&gt;.tool.json</c> (M91, no secret values), <c>&lt;key&gt;.flow.yaml</c>,
/// <c>&lt;key&gt;.pipeline.yaml</c>, <c>tevrin-pack.yaml</c>).
/// Every problem is reported at once (400 <c>IMPORT_INVALID</c>, <c>problems[]</c>) and nothing changes. An import that
/// would replace components is 409 <c>CONFLICT</c> (<c>reason: confirm_replace</c>, <c>replaces[]</c>) until it is sent
/// again with <c>confirm=true</c>; it then applies in one transaction. Over a pack limit: 409 <c>LIMIT_EXCEEDED</c>.
/// </summary>
public static class UserPackTransferEndpoints
{
    /// <summary>The largest import request: §4.103's 20 MB of files plus the multipart framing.</summary>
    public const long MaxRequestBytes = PackArchive.MaxTotalBytes + (1024 * 1024);

    internal static void MapTransfer(RouteGroupBuilder group)
    {
        group.MapPost("/import", ImportAsync)
            .WithName("ImportUserPack")
            .WithSummary("FR-462: import a pack .zip or single pack files (Contributor+). 400 IMPORT_INVALID lists every problem; 409 CONFLICT (reason confirm_replace) lists the components it would replace until confirm=true; 409 LIMIT_EXCEEDED.")
            // The cookie session's antiforgery header is checked by the Tevrin antiforgery middleware like any other write.
            .DisableAntiforgery()
            .WithMetadata(new RequestSizeLimitAttribute(MaxRequestBytes))
            .WithFormOptions(multipartBodyLengthLimit: MaxRequestBytes)
            .Produces<PackImportResultDto>()
            .Produces<PackImportProblemDetailsDto>(StatusCodes.Status400BadRequest, "application/problem+json")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .Produces<PackImportProblemDetailsDto>(StatusCodes.Status409Conflict, "application/problem+json");

        group.MapGet("/export", ExportAsync)
            .WithName("ExportUserPack")
            .WithSummary("FR-462: the pack as a .zip (Viewer+): tevrin-pack.yaml, agents/*.md, artifacts/*.schema.json, tools/*.tool.json, flows/*.flow.yaml, pipelines/*.pipeline.yaml (and pipelines/*.canvas.json for a canvas that does not compile); no secret values.")
            .Produces<Stream>(StatusCodes.Status200OK, "application/zip")
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<Results<Ok<PackImportResultDto>, ProblemHttpResult>> ImportAsync(
        Guid id, IFormFileCollection files, bool? confirm, IProjectAccess access, UserPackEditor editor, CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.CreateDraft, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var uploads = new List<PackUpload>();
        var single = files.Count == 1;
        foreach (var file in files.Take(PackArchive.MaxEntries + 1))
        {
            // Read at most one byte past the largest size the file may have: PackArchive reports it as too large.
            var cap = single && file.FileName.EndsWith(PackArchive.ZipExtension, StringComparison.OrdinalIgnoreCase) ? PackArchive.MaxZipBytes : PackArchive.MaxEntryBytes;
            uploads.Add(new PackUpload(file.FileName, await ReadCappedAsync(file, cap + 1, cancellationToken)));
        }

        var outcome = await editor.ImportAsync(id, PackArchive.Read(uploads), confirm ?? false, cancellationToken);
        if (outcome.Imported is { } imported)
        {
            return TypedResults.Ok(imported);
        }

        if (outcome.Problems.Count > 0)
        {
            return ApiProblems.ImportInvalid([.. outcome.Problems.Select(p => new PackImportProblemDto(p.Path, p.Message))]);
        }

        return outcome.ConfirmReplaces.Count > 0
            ? ApiProblems.ImportConfirm([.. outcome.ConfirmReplaces.Select(UserPackEditor.ToDto)])
            : ApiProblems.FromError(outcome.Error!);
    }

    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> ExportAsync(
        Guid id, IProjectAccess access, UserPackEditor editor, CancellationToken cancellationToken)
    {
        var grant = await access.CheckAsync(id, ProjectAction.View, cancellationToken);
        if (grant.IsFailure)
        {
            return ApiProblems.FromError(grant.Error!);
        }

        var export = await editor.ExportAsync(id, cancellationToken);
        return export.IsFailure
            ? ApiProblems.FromError(export.Error!)
            : TypedResults.File(export.Value.Zip, "application/zip", export.Value.FileName);
    }

    private static async Task<byte[]> ReadCappedAsync(IFormFile file, int max, CancellationToken cancellationToken)
    {
        await using var stream = file.OpenReadStream();
        using var collected = new MemoryStream();
        var buffer = new byte[81_920];
        int read;
        while (collected.Length < max && (read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, max - collected.Length)), cancellationToken)) > 0)
        {
            collected.Write(buffer, 0, read);
        }

        return collected.ToArray();
    }
}
