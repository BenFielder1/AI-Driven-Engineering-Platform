using Microsoft.Extensions.Configuration;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Tools;

namespace Tevrin.Engine.Runtime.Rules;

/// <summary>
/// FR-517: an existing setting an official pack's secret binds to when <c>Packs:Official:&lt;packId&gt;:Secrets:&lt;NAME&gt;</c>
/// isn't set (for example the forecasting desk's <c>BASE_URL</c> to <c>MarketData:Polymarket:BaseUrl</c>), so no deployed
/// variable changes, with the value used when neither is set (that setting's own default). <see cref="Accepts"/>, when set,
/// is the check the setting's adapter applies (the Alpaca asset URL must be the paper API): a value it refuses, from either
/// key, counts as unset, so the request fails as the adapter's did (the official <c>error_codes.unavailable</c>).
/// </summary>
public sealed record OfficialSecretFallback(string PackId, string Name, string ConfigurationKey, string? DefaultValue = null)
{
    public Func<string, bool>? Accepts { get; init; }
}

/// <summary>
/// FR-517, §4.122 (1.0.0): the secret values of an official pack's data sources come from instance configuration,
/// <c>Packs:Official:&lt;packId&gt;:Secrets:&lt;NAME&gt;</c>, then the setting a host registered as its
/// <see cref="OfficialSecretFallback"/>, then that fallback's default. An operator chose them, so they aren't confirmed per
/// host as a user pack's are. A name with no value is left out (the request fails with <c>SECRET_REQUIRED</c>). Values are
/// only ever used to send a request: never logged, recorded or returned.
/// </summary>
public sealed class OfficialPackSecrets(IEnumerable<OfficialSecretFallback> fallbacks, IConfiguration? configuration = null)
{
    private readonly IReadOnlyList<OfficialSecretFallback> _fallbacks = [.. fallbacks];

    /// <summary>The configuration key of official pack <paramref name="packId"/>'s secret <paramref name="name"/>.</summary>
    public static string KeyOf(string packId, string name) => $"Packs:Official:{packId}:Secrets:{name}";

    /// <summary>Secret <paramref name="name"/> of official pack <paramref name="packId"/>, or <c>null</c> when it has no value.</summary>
    public string? Get(string packId, string name)
    {
        ArgumentNullException.ThrowIfNull(packId);
        ArgumentNullException.ThrowIfNull(name);
        var fallback = _fallbacks.LastOrDefault(f => f.PackId == packId && f.Name == name);
        var value = NonEmpty(configuration?[KeyOf(packId, name)])
            ?? (fallback is null ? null : NonEmpty(configuration?[fallback.ConfigurationKey]) ?? NonEmpty(fallback.DefaultValue));
        return value is not null && fallback?.Accepts is { } accepts && !accepts(value) ? null : value;
    }

    /// <summary>The secret lookup of official pack <paramref name="packId"/>'s data sources.</summary>
    public PackSecretLookup LookupFor(string packId) =>
        (names, _) => Task.FromResult<IReadOnlyDictionary<string, PackSecretValue>>(names
            .Select(n => (Name: n, Value: Get(packId, n)))
            .Where(p => p.Value is not null)
            .ToDictionary(p => p.Name, p => new PackSecretValue(p.Value!, []), StringComparer.Ordinal));

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
