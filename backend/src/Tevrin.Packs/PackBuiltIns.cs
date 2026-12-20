using Tevrin.Packs.Coach;
using Tevrin.Packs.Forecasting;
using Tevrin.Packs.Markets;

namespace Tevrin.Packs;

/// <summary>FR-622 (1.1.0): whether a built-in is a check (a guard on a stage's <c>validate</c> or <c>veto</c>) or a stage's
/// handler.</summary>
public enum PackBuiltInKind
{
    Guard,
    Handler,
}

/// <summary>
/// FR-622 (1.1.0): a part of an official pack that stays in C# (SPEC §4.130: an item that isn't converted, or a Try item
/// that ended as one): its registered name, a title and a description the builder shows on the locked part, the run's
/// artifacts it reads (<paramref name="Inputs"/>, artifact keys) and the outside data providers it calls
/// (<paramref name="Providers"/>, e.g. <c>Polymarket</c>; empty when it calls none).
/// </summary>
public sealed record PackBuiltIn(
    string PackId,
    string Name,
    PackBuiltInKind Kind,
    string Title,
    string Description,
    IReadOnlyList<string> Inputs,
    IReadOnlyList<string> Providers);

/// <summary>
/// FR-622 (1.1.0): every official pack's built-ins, by pack folder. Only the official pack (or, from FR-624, a project copy
/// of it) may name one; any other user pack naming one gets <c>DEF_USER_PACK_CODE</c>, as for any guard or handler
/// (<c>UserPackDefinitionRules</c>). <c>PackBuiltInTests</c> checks the list is exactly what each pack registers.
/// </summary>
public static class PackBuiltIns
{
    public static IReadOnlyList<PackBuiltIn> All { get; } =
        [.. CoachBuiltIns.All, .. ForecastingBuiltIns.All, .. MarketsBuiltIns.All];

    /// <summary>The built-ins of pack <paramref name="packId"/>, in registration order.</summary>
    public static IReadOnlyList<PackBuiltIn> Of(string packId) => [.. All.Where(b => b.PackId == packId)];

    /// <summary>The built-in registered as <paramref name="name"/>, or <c>null</c>.</summary>
    public static PackBuiltIn? Find(string name) => All.FirstOrDefault(b => b.Name == name);
}
