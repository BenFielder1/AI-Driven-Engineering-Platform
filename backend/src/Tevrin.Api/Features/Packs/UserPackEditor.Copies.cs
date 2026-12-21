using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-624, §4.131 (1.1.0): project copies of official packs. Every write to <c>…/pack/*</c> goes through
/// <see cref="EditAsync{T}"/>: in one transaction it makes the project copy when the project still follows an official pack
/// (<see cref="EnsureCopyAsync"/>: the official content as it is now, with the origin's id and content hash), applies the
/// write to the copy, and records <c>PACK_CHANGED</c>, which goes out as the <c>packUpdated</c> live message after commit
/// (FR-626). The project row is locked first, so two first saves at once make one copy: the second waits, then writes to
/// the copy (a stale <c>version</c> is then 409 <c>CONFLICT</c>). <see cref="DiscardChangesAsync"/> removes a copy's
/// components and the project follows the official pack again; the copy's row and its pinned versions stay, so runs
/// already started keep their snapshot, and a later first save fills the same row again.
/// </summary>
internal sealed partial class UserPackEditor
{
    /// <summary>FR-624: the save that made the copy; the client's versions were the official content's, so they aren't
    /// checked (<see cref="Expect{T}"/>).</summary>
    private bool _freshCopy;

    /// <summary>A write to the project's pack (see the class summary); <paramref name="component"/>, <paramref name="key"/>
    /// and <paramref name="change"/> are <c>PACK_CHANGED</c>'s.</summary>
    public Task<Result<T>> EditAsync<T>(
        Guid projectId, string component, string? key, string change, Func<Task<Result<T>>> write, CancellationToken cancellationToken) =>
        EditCoreAsync(projectId, component, key, change, write, r => r.IsFailure ? r.Error : null, Result.Failure<T>, cancellationToken);

    /// <summary>As <see cref="EditAsync{T}"/>, for a write with no value (a delete).</summary>
    public Task<Result> EditAsync(
        Guid projectId, string component, string? key, string change, Func<Task<Result>> write, CancellationToken cancellationToken) =>
        EditCoreAsync(projectId, component, key, change, write, r => r.IsFailure ? r.Error : null, Result.Failure, cancellationToken);

    private async Task<TResult> EditCoreAsync<TResult>(
        Guid projectId,
        string component,
        string? key,
        string change,
        Func<Task<TResult>> write,
        Func<TResult, DomainError?> errorOf,
        Func<DomainError, TResult> fail,
        CancellationToken cancellationToken)
    {
        var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;
        try
        {
            var copied = await EnsureCopyAsync(projectId, cancellationToken);
            if (copied.IsFailure)
            {
                return fail(copied.Error!);
            }

            var result = await write();
            if (errorOf(result) is not null)
            {
                return result; // the transaction is rolled back with the copy
            }

            AddPackChanged(projectId, component, key, change, copied.Value);
            if (await SaveAsync(cancellationToken) is { } error)
            {
                return fail(error);
            }

            if (_copyOf is not null && _copyId is { } copyId)
            {
                // FR-624: the first save never leaves a copy that can't run (it is refused, and nothing is kept).
                if (copied.Value && await CopyProblemAsync(copyId, cancellationToken) is { } broken)
                {
                    return fail(broken);
                }

                // FR-624: every change to a copy is a new version of its row (discard-changes checks it); a rename already is.
                if (component != "pack")
                {
                    await db.Packs.Where(p => p.Id == copyId).ExecuteUpdateAsync(s => s.SetProperty(p => p.Title, p => p.Title), cancellationToken);
                }
            }

            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return result;
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }
    }

    /// <summary>FR-626: the <c>PACK_CHANGED</c> event (no prompt, value or secret).</summary>
    private void AddPackChanged(Guid projectId, string component, string? key, string change, bool copied) =>
        db.AddEvent(EventTypes.PackChanged, projectId, new { component, key, change, copied }, currentUser.Actor, time.GetUtcNow());

    /// <summary>
    /// FR-624: inside the caller's transaction, makes the project copy when the project follows an official pack: locks the
    /// project row, writes the pack row (the project's earlier, discarded copy row when it has one) with the origin's id and
    /// content hash, every component of the official content, and points the project at it. <c>true</c> when it made the
    /// copy; <c>false</c> when the project already has a pack of its own; <c>NOT_FOUND</c> or <c>PROJECT_KIND_MISMATCH</c>
    /// as <see cref="PackOfAsync"/>.
    /// </summary>
    private async Task<Result<bool>> EnsureCopyAsync(Guid projectId, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync($"SELECT id FROM projects WHERE id = {projectId} FOR UPDATE", cancellationToken);
        var pack = await PackOfAsync(projectId, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<bool>(pack.Error!);
        }

        if (_following is not { } followed)
        {
            _copyId = _copyOf is null ? null : pack.Value.Id;
            return Result.Success(false);
        }

        var origin = pack.Value;
        var now = time.GetUtcNow();
        var copy = await db.Packs.FirstOrDefaultAsync(k => k.ProjectId == projectId, cancellationToken);
        if (copy is null)
        {
            copy = new PackRecord { Kind = PackKind.User, ProjectId = projectId, CreatedBy = currentUser.UserId, CreatedAt = now };
            db.Packs.Add(copy);
        }

        copy.Title = origin.Title;
        (copy.OriginPackId, copy.OriginVersionId, copy.OriginContentHash) = (origin.Id, null, followed.Content.ContentHash);
        copy.OriginContent = OfficialPackCopy.WriteBase(followed.Content.Content); // what "your edits" are measured from
        if (await SaveAsync(cancellationToken) is { } packError)
        {
            return Result.Failure<bool>(packError);
        }

        var content = followed.Content.Content;
        await ApplyAsync(copy.Id, new PackImportPlan([], [], ComponentsOf(content), [], content), cancellationToken);
        if (await SaveAsync(cancellationToken) is { } componentError)
        {
            return Result.Failure<bool>(componentError);
        }

        var copyId = copy.Id;
        await db.Projects.Where(p => p.Id == projectId).ExecuteUpdateAsync(s => s.SetProperty(p => p.PackId, copyId), cancellationToken);
        (_following, _freshCopy, _copyId) = (null, true, copyId); // _copyOf stays the origin's id
        return Result.Success(true);
    }

    /// <summary>FR-624: the copy whose write this is (set by <see cref="EnsureCopyAsync"/>); <c>null</c> for a pack of the
    /// project's own.</summary>
    private Guid? _copyId;

    /// <summary>FR-624: 409 <c>PACK_INVALID</c> (every problem listed) when copy <paramref name="copyId"/> can't run as it
    /// is now: a pipeline or rule with a problem.</summary>
    private async Task<DomainError?> CopyProblemAsync(Guid copyId, CancellationToken cancellationToken)
    {
        var content = await UserPackContents.LoadAsync(db, copyId, cancellationToken);
        var compiled = UserPackCompiler.Compile(content, slug: null, runs.OfficialNames(_copyOf), cancellationToken);
        return compiled.CanRun && compiled.Diagnostics.Count == 0 ? null : UserPackRuns.Invalid(compiled.Diagnostics, compiled.RuleDiagnostics);
    }

    /// <summary>
    /// FR-624: <c>POST …/pack/discard-changes</c>. The copy's row must still be <paramref name="request"/>'s version (xmin;
    /// else 409 <c>CONFLICT</c>); a project that isn't on a copy of an official pack is 409 <c>PROJECT_KIND_MISMATCH</c>. The
    /// copy's components (and secrets) are deleted, its origin is cleared, the project follows the official pack again, and
    /// <c>PACK_CHANGED</c> (<c>discarded</c>) is recorded. Answers the Pack page summary as it is now.
    /// </summary>
    public async Task<Result<PackPageDto>> DiscardChangesAsync(Guid projectId, DiscardPackChangesRequest request, CancellationToken cancellationToken)
    {
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            await db.Database.ExecuteSqlAsync($"SELECT id FROM projects WHERE id = {projectId} FOR UPDATE", cancellationToken);
            var pack = await PackOfAsync(projectId, cancellationToken, track: true);
            if (pack.IsFailure)
            {
                return Result.Failure<PackPageDto>(pack.Error!);
            }

            var copy = pack.Value;
            if (_following is not null || _copyOf is null || copy.OriginPackId is not { } originId)
            {
                return Result.Failure<PackPageDto>(new DomainError(ErrorCodes.ProjectKindMismatch, "This project's pack isn't an edited copy of an official pack."));
            }

            Expect(copy, request.Version);
            (copy.OriginPackId, copy.OriginVersionId, copy.OriginContentHash, copy.OriginContent) = (null, null, null, null);
            if (await SaveAsync(cancellationToken) is { } error)
            {
                return Result.Failure<PackPageDto>(error);
            }

            var copyId = copy.Id;
            var now = time.GetUtcNow();
            foreach (var name in await db.PackSecrets.Where(c => c.PackId == copyId).OrderBy(c => c.Name).Select(c => c.Name).ToListAsync(cancellationToken))
            {
                // FR-455: each secret (and its value) removed is audited, as a delete is.
                db.AddEvent(EventTypes.PackSecretChanged, projectId, new { name, change = "removed" }, currentUser.Actor, now);
            }

            await db.PackPipelines.Where(c => c.PackId == copyId).ExecuteDeleteAsync(cancellationToken);
            await db.PackFlows.Where(c => c.PackId == copyId).ExecuteDeleteAsync(cancellationToken);
            await db.PackAgents.Where(c => c.PackId == copyId).ExecuteDeleteAsync(cancellationToken);
            await db.PackArtifactTemplates.Where(c => c.PackId == copyId).ExecuteDeleteAsync(cancellationToken);
            await db.PackTools.Where(c => c.PackId == copyId).ExecuteDeleteAsync(cancellationToken);
            await db.PackRules.Where(c => c.PackId == copyId).ExecuteDeleteAsync(cancellationToken);
            await db.PackSecrets.Where(c => c.PackId == copyId).ExecuteDeleteAsync(cancellationToken);
            await db.Projects.Where(p => p.Id == projectId).ExecuteUpdateAsync(s => s.SetProperty(p => p.PackId, originId), cancellationToken);
            AddPackChanged(projectId, "pack", null, "discarded", copied: false);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return await SummaryAsync(projectId, cancellationToken);
    }

    /// <summary>Every component of <paramref name="content"/>, as an import plan's added list.</summary>
    private static List<PackComponentRef> ComponentsOf(UserPackContent content) =>
    [
        .. content.Agents.Select(a => new PackComponentRef(PackComponentKind.Agent, a.Key)),
        .. content.Artifacts.Select(a => new PackComponentRef(PackComponentKind.ArtifactTemplate, a.Key)),
        .. content.Tools.Select(t => new PackComponentRef(PackComponentKind.Tool, t.Key)),
        .. content.Rules.Select(r => new PackComponentRef(PackComponentKind.Rule, r.Key)),
        .. content.Flows.Select(f => new PackComponentRef(PackComponentKind.Flow, f.Key)),
        .. content.Pipelines.Select(p => new PackComponentRef(PackComponentKind.Pipeline, p.Key)),
    ];
}
