using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-626 (1.1.0): the Pack page summary, for any engine project's pack: its own, the official pack it follows, or its copy
/// of one. The reads are a fixed number of queries whatever the pack's size (the project and pack, the seven component
/// tables, the secrets' states, the listing's summary and, for a copy, its origin): no query per component. The rest is
/// <see cref="PackPageBuilder"/> (pure).
/// </summary>
internal sealed partial class UserPackEditor
{
    /// <summary>FR-624: the components, then the secret declarations, that differ from <paramref name="before"/> to
    /// <paramref name="after"/>.</summary>
    private static List<PackComponentDifferenceDto> Differences(
        UserPackContent before,
        UserPackContent after,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? hostsBefore,
        IReadOnlyDictionary<string, IReadOnlyList<string>>? hostsAfter) =>
    [
        .. PackCopyDiff.Compare(before, after).Select(d => new PackComponentDifferenceDto(PackImportPlanner.Noun(d.Kind), d.Key, d.Change)),
        .. PackCopyDiff.CompareSecrets(before.Secrets, after.Secrets, hostsBefore, hostsAfter).Select(d => new PackComponentDifferenceDto("secret", d.Name, d.Change)),
    ];

    public async Task<Result<PackPageDto>> SummaryAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var pack = await PackOfAsync(projectId, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<PackPageDto>(pack.Error!);
        }

        var record = pack.Value;
        var content = await ContentAsync(record.Id, cancellationToken);
        var source = _following is not null ? PackSourceDto.Official : _copyOf is not null ? PackSourceDto.Copy : PackSourceDto.Own;
        var secrets = source == PackSourceDto.Official
            ? []
            : await db.PackSecrets.AsNoTracking()
                .Where(s => s.PackId == record.Id)
                .Select(s => new PackSecretState(s.Name, s.ValueEncrypted != null, s.ConfirmedHosts))
                .ToListAsync(cancellationToken);

        // The purpose is the listing's summary: the official pack's for it and its copies, else the pack's own.
        var origin = source == PackSourceDto.Copy
            ? await db.Packs.AsNoTracking().Where(o => o.Id == record.OriginPackId).Select(o => new { o.Id, o.Slug, o.Title }).FirstOrDefaultAsync(cancellationToken)
            : null;
        var listingPackId = origin?.Id ?? record.Id;
        var purpose = await db.PackListings.AsNoTracking().Where(l => l.PackId == listingPackId).Select(l => l.Summary).FirstOrDefaultAsync(cancellationToken);

        PackCopyDto? copy = null;
        if (origin is not null && officialPacks.Find(origin.Slug) is { } official)
        {
            // FR-624: the copy's own edits are measured from the content it started from; Tevrin's updates from that to now.
            var start = OfficialPackCopy.ReadBase(record.OriginContent) ?? official.Content;
            var newer = !string.Equals(official.ContentHash, record.OriginContentHash, StringComparison.Ordinal);
            var hosts = secrets.ToDictionary(s => s.Name, s => (IReadOnlyList<string>)[.. s.ConfirmedHosts], StringComparer.Ordinal);
            copy = new PackCopyDto(
                origin.Id,
                origin.Slug!,
                origin.Title,
                newer,
                Differences(start, content, null, hosts),
                newer ? Differences(start, official.Content, null, null) : []);
        }

        // An official pack's pipelines are the registered definitions (FR-449's graph of what actually runs).
        var registered = new Dictionary<string, PipelineDefinition>(StringComparer.Ordinal);
        if (source == PackSourceDto.Official && registryHost.Registry is { } registry)
        {
            foreach (var pipeline in content.Pipelines)
            {
                if (registry.TryGet(pipeline.Key, out var loaded) && loaded.Definition is { } definition)
                {
                    registered[pipeline.Key] = definition;
                }
            }
        }

        return Result.Success(PackPageBuilder.Build(
            new PackPageInput(source, record.Title, string.IsNullOrWhiteSpace(purpose) ? null : purpose, content, runs.OfficialNames(_copyOf))
            {
                Version = source == PackSourceDto.Official ? null : record.RowVersion,
                OriginPackId = _copyOf,
                Secrets = secrets,
                Registered = registered,
                Copy = copy,
            },
            cancellationToken));
    }
}
