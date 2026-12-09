using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Platform.Domain.Access;

/// <summary>§4.122: where a run is: the publisher's own engine project, or an app workspace (§4.112).</summary>
public enum SecretRunContext
{
    PublisherProject = 0,
    AppWorkspace = 1,
}

/// <summary>§4.122: whose value a run uses for one secret, or <see cref="Refused"/> (<c>SECRET_REQUIRED</c>).</summary>
public enum SecretValueSource
{
    /// <summary>The publisher's value (if it has none, the call fails as an unset secret does).</summary>
    Publisher = 0,

    /// <summary>The app's own value.</summary>
    Consumer = 1,

    /// <summary>The start is refused with 409 <c>SECRET_REQUIRED</c> naming the secret; never a silent fall back.</summary>
    Refused = 2,
}

/// <summary>FR-523: what an app's owner sees for one of a workflow's secrets (wire values <c>not_set</c>, <c>set</c>,
/// <c>needs_confirming</c>).</summary>
public enum ConsumerSecretState
{
    /// <summary>The app has given no value.</summary>
    NotSet = 0,

    /// <summary>A value is stored and confirmed for every host the version sends it to.</summary>
    Set = 1,

    /// <summary>A value is stored, but the version sends it to a host the owner hasn't confirmed.</summary>
    NeedsConfirming = 2,
}

/// <summary>§4.122: an app's stored value for one secret, as the rule needs it: only the hosts it is confirmed for.</summary>
public sealed record ConsumerSecretFacts(IReadOnlyCollection<string> ConfirmedHosts);

/// <summary>§4.122: one secret a run's version reaches: who provides it, the app's stored value (or <c>null</c>) and the
/// hosts the version sends it to.</summary>
public sealed record SecretUseFacts(string Name, UserPackSecretProvider ProvidedBy, ConsumerSecretFacts? Consumer, IReadOnlyCollection<string> Hosts);

/// <summary>
/// FR-523, FR-524, §4.122 (1.0.0, M102): which value a run uses for a secret, pure. In the publisher's engine project it is
/// always the publisher's. In an app workspace: <c>publisher</c> → the publisher's; <c>either</c> → the app's when set and
/// confirmed, the publisher's when not set, refused when set but not confirmed for a host; <c>consumer</c> → the app's when
/// set and confirmed, else refused. A value is confirmed when every host the version sends it to is in its confirmed set
/// (a subset needs nothing more). Hosts compare as <see cref="PackSecretHosts.Normalise"/> does. M103 applies it when a run
/// starts, against the version the run pins; this milestone also uses <see cref="State"/> for the app's Access page.
/// </summary>
public static class ConsumerSecretRules
{
    /// <summary>The longest value an app may give (the pack secrets' limit: it is sent in a request header).</summary>
    public const int MaxValueLength = 4_000;

    /// <summary>The shortest value an app may give, so the last 4 characters shown are never the whole value.</summary>
    public const int MinValueLength = 8;

    public const string ValueField = "value";

    public const string HostsField = "confirmHosts";

    /// <summary>§4.122: the value source for one secret of one run.</summary>
    public static SecretValueSource Resolve(
        SecretRunContext context, UserPackSecretProvider providedBy, ConsumerSecretFacts? consumer, IReadOnlyCollection<string> versionHosts)
    {
        ArgumentNullException.ThrowIfNull(versionHosts);
        if (context == SecretRunContext.PublisherProject || providedBy == UserPackSecretProvider.Publisher)
        {
            return SecretValueSource.Publisher;
        }

        if (consumer is null)
        {
            return providedBy == UserPackSecretProvider.Either ? SecretValueSource.Publisher : SecretValueSource.Refused;
        }

        return IsConfirmed(consumer.ConfirmedHosts, versionHosts) ? SecretValueSource.Consumer : SecretValueSource.Refused;
    }

    /// <summary>FR-524: the names of the secrets that refuse a start in <paramref name="context"/>, sorted (empty when none
    /// does). Pass only the secrets a stage of the pipeline can reach.</summary>
    public static IReadOnlyList<string> Required(SecretRunContext context, IEnumerable<SecretUseFacts> uses)
    {
        ArgumentNullException.ThrowIfNull(uses);
        return [.. uses
            .Where(u => Resolve(context, u.ProvidedBy, u.Consumer, u.Hosts) == SecretValueSource.Refused)
            .Select(u => u.Name)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)];
    }

    /// <summary>§4.122: whether a value confirmed for <paramref name="confirmed"/> may go to every one of
    /// <paramref name="versionHosts"/>.</summary>
    public static bool IsConfirmed(IEnumerable<string> confirmed, IEnumerable<string> versionHosts)
    {
        ArgumentNullException.ThrowIfNull(confirmed);
        ArgumentNullException.ThrowIfNull(versionHosts);
        var known = confirmed.Select(PackSecretHosts.Normalise).ToHashSet(StringComparer.Ordinal);
        return versionHosts.Select(PackSecretHosts.Normalise).All(known.Contains);
    }

    /// <summary>FR-523: the state an app's owner sees: not set, set, or needs confirming (a host the latest version uses
    /// isn't confirmed).</summary>
    public static ConsumerSecretState State(ConsumerSecretFacts? stored, IReadOnlyCollection<string> latestHosts)
    {
        ArgumentNullException.ThrowIfNull(latestHosts);
        return stored is null ? ConsumerSecretState.NotSet
            : IsConfirmed(stored.ConfirmedHosts, latestHosts) ? ConsumerSecretState.Set
            : ConsumerSecretState.NeedsConfirming;
    }

    /// <summary>FR-523: only <c>either</c> and <c>consumer</c> secrets take an app's value; a <c>publisher</c> one is 400
    /// <c>VALIDATION</c>.</summary>
    public static DomainError? CheckProvider(string name, UserPackSecretProvider providedBy) =>
        providedBy == UserPackSecretProvider.Publisher
            ? new DomainError(EngineErrorCodes.Validation, $"The publisher provides '{name}', so an app can't give its own value.") { Field = "name" }
            : null;

    /// <summary>
    /// FR-523: an owner's PUT. A value, when given, is 8–4,000 printable ASCII characters (it is sent in a request header);
    /// with no value one must be stored already (the call only confirms hosts). <paramref name="confirmHosts"/> must be
    /// exactly the hosts listed now (<paramref name="latestHosts"/>), so a page loaded before a new version added a host
    /// can't confirm it unseen. Returns the hosts to store, normalised and sorted.
    /// </summary>
    public static Result<IReadOnlyList<string>> CheckSet(string? value, bool hasStoredValue, IReadOnlyList<string>? confirmHosts, IReadOnlyCollection<string> latestHosts)
    {
        ArgumentNullException.ThrowIfNull(latestHosts);
        if (value is null)
        {
            if (!hasStoredValue)
            {
                return Invalid(ValueField, "A value is required.");
            }
        }
        else if (ValueProblem(value) is { } problem)
        {
            return Invalid(ValueField, problem);
        }

        var hosts = PackSecretHosts.Check(confirmHosts);
        if (hosts.IsFailure)
        {
            return Invalid(HostsField, hosts.Error!.Message);
        }

        var listed = latestHosts.Select(PackSecretHosts.Normalise).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        return hosts.Value.SequenceEqual(listed, StringComparer.Ordinal)
            ? Result.Success(hosts.Value)
            : Invalid(HostsField, listed.Count == 0
                ? "This secret isn't sent to any host now: confirm no hosts."
                : $"Confirm exactly the hosts the workflow sends it to: {string.Join(", ", listed)}. Reload the page if they changed.");
    }

    /// <summary>The last 4 characters shown for a stored value (values are at least <see cref="MinValueLength"/> long).</summary>
    public static string Last4(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Length <= 4 ? value : value[^4..];
    }

    private static string? ValueProblem(string value) =>
        string.IsNullOrWhiteSpace(value) ? "A value is required."
        : value.Length < MinValueLength ? $"Use at least {MinValueLength} characters."
        : value.Length > MaxValueLength ? $"Use at most {MaxValueLength} characters."
        : value.Any(char.IsControl) ? "A secret value can't contain line breaks or control characters."
        : value.Any(c => c > '~') ? "A secret value can contain only ASCII characters: it is sent in a request header."
        : null;

    private static Result<IReadOnlyList<string>> Invalid(string field, string message) =>
        Result.Failure<IReadOnlyList<string>>(new DomainError(EngineErrorCodes.Validation, message) { Field = field });
}
