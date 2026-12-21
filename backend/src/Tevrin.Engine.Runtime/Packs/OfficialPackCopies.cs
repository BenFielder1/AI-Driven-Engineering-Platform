using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Packs;

/// <summary>
/// FR-624 (1.1.0): an official pack's content as a project copy starts with it: its folder read with the user packs' import
/// reader and planned into an empty pack (<see cref="PackFolderReader"/>, <see cref="PackImportPlanner"/>), each pipeline
/// naming its own agents' prompts (<see cref="OfficialPackCopy.LocalisePrompts"/>), and the folder's content hash
/// (<see cref="OfficialPackCopy.ContentHash"/>). Reads of an engine project that follows the pack show this content, and
/// its first saved change writes it with the change.
/// </summary>
public sealed record OfficialPackContent(string PackId, UserPackContent Content, string ContentHash);

/// <summary>FR-624: reads an official pack's folder as a project copy's starting content. Pure.</summary>
public static class OfficialPackCopies
{
    public static OfficialPackContent Read(string packId, IReadOnlyList<PackFileText> files, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(packId);
        ArgumentNullException.ThrowIfNull(files);
        var import = PackFolderReader.Read(files);
        var agents = import.Agents.Select(a => a.Key).ToHashSet(StringComparer.Ordinal);
        var localised = import with
        {
            Pipelines = [.. import.Pipelines.Select(p => p with { Yaml = OfficialPackCopy.LocalisePrompts(p.Yaml, packId, agents) })],
        };
        var plan = PackImportPlanner.Plan(UserPackContent.Empty, localised, cancellationToken);
        return new OfficialPackContent(packId, plan.Merged, OfficialPackCopy.ContentHash(files));
    }
}
