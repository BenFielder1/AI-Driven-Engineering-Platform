using System.Text;
using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Platform.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>FR-462: the outcome of an import. Exactly one of <see cref="Imported"/>, <see cref="Problems"/> (400
/// <c>IMPORT_INVALID</c>), <see cref="ConfirmReplaces"/> (409 <c>CONFLICT</c> until the caller confirms) and
/// <see cref="Error"/> is set.</summary>
internal sealed record PackImportOutcome(
    PackImportResultDto? Imported,
    IReadOnlyList<PackImportProblem> Problems,
    IReadOnlyList<PackComponentRef> ConfirmReplaces,
    DomainError? Error);

/// <summary>FR-462: an exported pack: the zip and its file name.</summary>
internal sealed record PackExportFile(byte[] Zip, string FileName);

/// <summary>
/// FR-462 (1.0.0 M90): import and export. The rules are the engine's (<see cref="PackArchive"/>,
/// <see cref="PackImportReader"/>, <see cref="PackImportPlanner"/>, <see cref="PackExport"/>); this loads, applies and saves.
/// An import runs in one transaction holding the pack row's lock, so it is checked against the pack as it is when it
/// applies, and either every component is saved or none is.
/// </summary>
internal sealed partial class UserPackEditor
{
    public async Task<Result<PackExportFile>> ExportAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var pack = await PackOfAsync(projectId, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<PackExportFile>(pack.Error!);
        }

        if (_copyOf is not null)
        {
            return Result.Failure<PackExportFile>(Platform.Packs.UserPackOf.NotPublishable()); // FR-625
        }

        var content = await UserPackContents.LoadAsync(db, pack.Value.Id, cancellationToken);
        return Result.Success(new PackExportFile(PackExport.Write(pack.Value.Title, content), ExportFileName(pack.Value.Slug ?? pack.Value.Title)));
    }

    public async Task<PackImportOutcome> ImportAsync(Guid projectId, PackFileSet files, bool confirm, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(files);
        var import = PackImportReader.Read(files);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // FR-624: importing into a project that follows an official pack makes the project copy first, in this transaction.
        var copied = await EnsureCopyAsync(projectId, cancellationToken);
        if (copied.IsFailure)
        {
            return Failed(copied.Error!);
        }

        var pack = await PackOfAsync(projectId, cancellationToken);
        if (pack.IsFailure)
        {
            return Failed(pack.Error!);
        }

        var packId = pack.Value.Id;
        await db.Database.ExecuteSqlAsync($"SELECT id FROM packs WHERE id = {packId} FOR UPDATE", cancellationToken);
        var plan = PackImportPlanner.Plan(await UserPackContents.LoadAsync(db, packId, cancellationToken), import, cancellationToken);
        if (plan.Problems.Count > 0)
        {
            return new PackImportOutcome(null, plan.Problems, [], null);
        }

        if (plan.LimitErrors.Count > 0)
        {
            return Failed(plan.LimitErrors[0]);
        }

        if (plan.Replaced.Count > 0 && !confirm)
        {
            return new PackImportOutcome(null, [], plan.Replaced, null);
        }

        await ApplyAsync(packId, plan, cancellationToken);
        AddPackChanged(projectId, "pack", null, "imported", copied.Value);
        if (await SaveAsync(cancellationToken) is { } error)
        {
            return Failed(error);
        }

        if (_copyOf is not null)
        {
            // FR-624: an import that makes the copy never leaves one that can't run; every change to a copy is a new version.
            if (copied.Value && await CopyProblemAsync(packId, cancellationToken) is { } broken)
            {
                return Failed(broken);
            }

            await db.Packs.Where(p => p.Id == packId).ExecuteUpdateAsync(s => s.SetProperty(p => p.Title, p => p.Title), cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        var saved = await db.Packs.AsNoTracking().FirstAsync(p => p.Id == packId, cancellationToken);
        return new PackImportOutcome(
            new PackImportResultDto([.. plan.Added.Select(ToDto)], [.. plan.Replaced.Select(ToDto)], await ToDtoAsync(saved, cancellationToken)),
            [],
            [],
            null);
    }

    /// <summary>FR-462: the wire form of a component reference.</summary>
    public static PackComponentRefDto ToDto(PackComponentRef component) => new(PackImportPlanner.Noun(component.Kind), component.Key);

    private async Task ApplyAsync(Guid packId, PackImportPlan plan, CancellationToken cancellationToken)
    {
        var merged = plan.Merged;
        var touched = plan.Added.Concat(plan.Replaced).ToList();
        var keys = touched.Select(c => c.Key).Distinct(StringComparer.Ordinal).ToList();

        var agentRows = await db.PackAgents.Where(a => a.PackId == packId && keys.Contains(a.Key)).ToDictionaryAsync(a => a.Key, StringComparer.Ordinal, cancellationToken);
        foreach (var key in KeysOf(touched, PackComponentKind.Agent))
        {
            var agent = merged.Agents.First(a => a.Key == key);
            var row = agentRows.GetValueOrDefault(key) ?? db.PackAgents.Add(new PackAgent { PackId = packId, Key = key }).Entity;
            (row.Title, row.Description, row.Prompt, row.PromptVersion, row.Model, row.Provider, row.Tools) =
                (agent.Title, agent.Description, agent.Prompt, agent.PromptVersion, agent.Model, agent.Provider, [.. agent.Tools]);
        }

        var templateRows = await db.PackArtifactTemplates.Where(a => a.PackId == packId && keys.Contains(a.Key)).ToDictionaryAsync(a => a.Key, StringComparer.Ordinal, cancellationToken);
        foreach (var key in KeysOf(touched, PackComponentKind.ArtifactTemplate))
        {
            var t = merged.Artifacts.First(a => a.Key == key);
            var row = templateRows.GetValueOrDefault(key) ?? db.PackArtifactTemplates.Add(new PackArtifactTemplate { PackId = packId, Key = key }).Entity;
            (row.Title, row.Format, row.Schema, row.Skeleton, row.Approval, row.Cascade, row.Input, row.Scope) =
                (t.Title, t.Format, t.Schema, t.Skeleton, t.Approval, t.Cascade, t.Input, t.Scope);
        }

        var toolRows = await db.PackTools.Where(t => t.PackId == packId && keys.Contains(t.Key)).ToDictionaryAsync(t => t.Key, StringComparer.Ordinal, cancellationToken);
        foreach (var key in KeysOf(touched, PackComponentKind.Tool))
        {
            var tool = merged.Tools.First(t => t.Key == key);
            var row = toolRows.GetValueOrDefault(key) ?? db.PackTools.Add(new PackTool { PackId = packId, Key = key }).Entity;
            (row.Title, row.Description, row.InputSchema, row.Method, row.Url, row.Headers, row.Tier) =
                (tool.Title, tool.Description, tool.InputSchema, tool.Method, tool.Url, new Dictionary<string, string>(tool.Headers, StringComparer.Ordinal), tool.Tier);
        }

        // FR-513 (M94): rules, with their examples.
        var ruleRows = await db.PackRules.Where(r => r.PackId == packId && keys.Contains(r.Key)).ToDictionaryAsync(r => r.Key, StringComparer.Ordinal, cancellationToken);
        foreach (var key in KeysOf(touched, PackComponentKind.Rule))
        {
            var rule = merged.Rules.First(r => r.Key == key);
            var row = ruleRows.GetValueOrDefault(key) ?? db.PackRules.Add(new PackRule { PackId = packId, Key = key }).Entity;
            (row.Type, row.Title, row.Definition, row.Examples) = (rule.Type, rule.Title, rule.Definition, rule.Examples ?? "[]");
        }

        var flowRows = await db.PackFlows.Where(f => f.PackId == packId && keys.Contains(f.Key)).ToDictionaryAsync(f => f.Key, StringComparer.Ordinal, cancellationToken);
        foreach (var key in KeysOf(touched, PackComponentKind.Flow))
        {
            var flow = merged.Flows.First(f => f.Key == key);
            var row = flowRows.GetValueOrDefault(key) ?? db.PackFlows.Add(new PackFlow { PackId = packId, Key = key }).Entity;
            (row.Title, row.Kind, row.Config) = (flow.Title, flow.Kind, flow.Config);
        }

        // FR-522 (M101): secret declarations (name, description, provider); a new one has no value, an existing one keeps its own.
        var secretRows = await db.PackSecrets.Where(r => r.PackId == packId).ToDictionaryAsync(r => r.Name, StringComparer.Ordinal, cancellationToken);
        foreach (var secret in merged.Secrets)
        {
            var provider = ToStored(secret.ProvidedBy);
            if (secretRows.TryGetValue(secret.Name, out var existing) && existing.Description == secret.Description && existing.ProvidedBy == provider)
            {
                continue;
            }

            var row = existing ?? db.PackSecrets.Add(new PackSecret { PackId = packId, Name = secret.Name }).Entity;
            (row.Description, row.ProvidedBy, row.UpdatedAt) = (secret.Description, provider, time.GetUtcNow());
        }

        var pipelineRows = await db.PackPipelines.Where(p => p.PackId == packId && keys.Contains(p.Key)).ToDictionaryAsync(p => p.Key, StringComparer.Ordinal, cancellationToken);
        foreach (var key in KeysOf(touched, PackComponentKind.Pipeline))
        {
            var pipeline = merged.Pipelines.First(p => p.Key == key);
            var row = pipelineRows.GetValueOrDefault(key) ?? db.PackPipelines.Add(new PackPipeline { PackId = packId, Key = key }).Entity;
            (row.Title, row.Mode, row.Yaml, row.Canvas) = (pipeline.Title, pipeline.Mode, pipeline.Yaml, pipeline.Canvas);
        }
    }

    private static PackSecretProvider ToStored(UserPackSecretProvider provider) => provider switch
    {
        UserPackSecretProvider.Either => PackSecretProvider.Either,
        UserPackSecretProvider.Consumer => PackSecretProvider.Consumer,
        _ => PackSecretProvider.Publisher,
    };

    private static IEnumerable<string> KeysOf(IEnumerable<PackComponentRef> components, PackComponentKind kind) =>
        components.Where(c => c.Kind == kind).Select(c => c.Key);

    private static PackImportOutcome Failed(DomainError error) => new(null, [], [], error);

    /// <summary>The export's file name: the pack's slug, or its title in lower-case letters, digits and hyphens.</summary>
    private static string ExportFileName(string name)
    {
        var slug = new StringBuilder();
        foreach (var c in name.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                slug.Append(c);
            }
            else if (slug.Length > 0 && slug[^1] != '-')
            {
                slug.Append('-');
            }
        }

        var stem = slug.ToString().Trim('-');
        stem = stem.Length > 40 ? stem[..40].TrimEnd('-') : stem;
        return (stem.Length == 0 ? "pack" : stem) + ".tevrin-pack.zip";
    }
}
