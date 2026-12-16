using Microsoft.Extensions.DependencyInjection;

namespace Tevrin.Packs;

/// <summary>
/// FR-579 (1.1.0): the compiled part of a pack folder in a host: what <see cref="OfficialPacks.AddOfficialPacks"/> binds in
/// DI for pack <see cref="PackId"/> besides its folder's files (its guards, stage handlers, inputs sources and context
/// providers). A folder with only definitions, schemas, prompts and rules needs none. Found by reflection, so adding one
/// needs no other code change.
/// </summary>
public interface IPackServices
{
    /// <summary>The pack id (its folder's name).</summary>
    string PackId { get; }

    /// <summary>Binds the pack's compiled components in <paramref name="services"/>.</summary>
    void AddServices(IServiceCollection services);
}
