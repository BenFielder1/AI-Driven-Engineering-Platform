using System.Reflection;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-579 (1.1.0): finds an assembly's packs by folder. Every embedded resource named
/// <c>Packs/&lt;pack id&gt;/&lt;kind&gt;/&lt;file&gt;</c> (<see cref="EmbeddedPack.FolderOf"/>) belongs to the pack of that
/// folder, so a new pack is a new folder. A folder whose pack has compiled code is registered by the assembly's
/// <see cref="EmbeddedPack"/> class with that <see cref="IPipelinePack.Id"/> (which names its files, guards, handlers and
/// aliases); any other folder is registered as it stands (<see cref="FolderPack"/>: every definition, schema, prompt and
/// rule file in it).
/// </summary>
public static class PackFolders
{
    /// <summary>The pack ids of <paramref name="assembly"/>'s folders, in ordinal order.</summary>
    public static IReadOnlyList<string> IdsIn(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        return
        [
            .. assembly.GetManifestResourceNames()
                .Where(n => n.StartsWith(EmbeddedPack.PacksFolder, StringComparison.Ordinal))
                .Select(n => n[EmbeddedPack.PacksFolder.Length..])
                .Where(n => n.IndexOf('/', StringComparison.Ordinal) > 0)
                .Select(n => n[..n.IndexOf('/', StringComparison.Ordinal)])
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// One pack per folder of <paramref name="assembly"/>. Folders named in <paramref name="order"/> come first, in that
    /// order (the order the registry lists their pipelines in); the rest follow in ordinal order. A pack class whose id
    /// has no folder is a programming error.
    /// </summary>
    public static IReadOnlyList<EmbeddedPack> Discover(Assembly assembly, IReadOnlyList<string>? order = null)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var ids = IdsIn(assembly);
        var classes = PackClasses(assembly);
        if (classes.Keys.FirstOrDefault(id => !ids.Contains(id, StringComparer.Ordinal)) is { } orphan)
        {
            throw new InvalidOperationException($"Pack '{orphan}' has a pack class but no '{EmbeddedPack.FolderOf(orphan)}' folder in {assembly.GetName().Name}.");
        }

        var rank = (order ?? []).Select((id, i) => (id, i)).DistinctBy(r => r.id, StringComparer.Ordinal)
            .ToDictionary(r => r.id, r => r.i, StringComparer.Ordinal);
        return
        [
            .. ids
                .OrderBy(id => rank.GetValueOrDefault(id, int.MaxValue))
                .ThenBy(id => id, StringComparer.Ordinal)
                .Select(id => classes.GetValueOrDefault(id) ?? new FolderPack(assembly, id)),
        ];
    }

    /// <summary>The assembly's concrete <see cref="EmbeddedPack"/> classes with a public parameterless constructor, by id.</summary>
    private static Dictionary<string, EmbeddedPack> PackClasses(Assembly assembly)
    {
        var packs = new Dictionary<string, EmbeddedPack>(StringComparer.Ordinal);
        foreach (var type in assembly.GetTypes().Where(t => t is { IsClass: true, IsAbstract: false } && typeof(EmbeddedPack).IsAssignableFrom(t)
            && t.GetConstructor(Type.EmptyTypes) is not null))
        {
            var pack = (EmbeddedPack)Activator.CreateInstance(type)!;
            if (!packs.TryAdd(pack.Id, pack))
            {
                throw new InvalidOperationException($"Pack '{pack.Id}' has two pack classes in {assembly.GetName().Name}.");
            }
        }

        return packs;
    }
}

/// <summary>FR-579 (1.1.0): a pack folder with no compiled code, registered as it stands: every definition, schema,
/// prompt and rule file in <c>Packs/&lt;id&gt;/</c> of <paramref name="assembly"/>, in ordinal order.</summary>
public sealed class FolderPack(Assembly assembly, string id) : EmbeddedPack
{
    public override string Id => id;

    protected override Assembly ResourceAssembly => assembly;
}
