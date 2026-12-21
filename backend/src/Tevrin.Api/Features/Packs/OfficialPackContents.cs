using System.Collections.Concurrent;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-624 (1.1.0): each official pack's content as a project copy starts with it (<see cref="OfficialPackCopies"/>), read
/// once per process from the pack's embedded folder (the registered <see cref="EmbeddedPack"/> with a
/// <see cref="EmbeddedPack.ManifestFile"/>), with its content hash. A pack without a folder in the pack format (a test
/// fixture pack) has none, so its projects keep 1.0.0's <c>PROJECT_KIND_MISMATCH</c> on <c>/pack/*</c>. Singleton: the
/// folders can't change while the process runs.
/// </summary>
public sealed class OfficialPackContents(IEnumerable<IPipelinePack> packs)
{
    private readonly ConcurrentDictionary<string, Lazy<OfficialPackContent?>> _contents = new(StringComparer.Ordinal);

    /// <summary>The content of official pack <paramref name="packId"/>, or <c>null</c> when no pack folder has that id.</summary>
    public OfficialPackContent? Find(string? packId) =>
        packId is null ? null : _contents.GetOrAdd(packId, id => new Lazy<OfficialPackContent?>(() => Load(id))).Value;

    private OfficialPackContent? Load(string packId)
    {
        if (packs.OfType<EmbeddedPack>().FirstOrDefault(p => string.Equals(p.Id, packId, StringComparison.Ordinal)) is not { } pack)
        {
            return null;
        }

        var files = pack.PackFiles();
        return files.Any(f => f.Path == EmbeddedPack.ManifestFile) ? OfficialPackCopies.Read(packId, files) : null;
    }
}
