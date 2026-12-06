using System.Diagnostics.Metrics;

namespace Tevrin.Auth.Server;

/// <summary>SPEC §8 Observability: counters of tokens issued and refused (by reason, the OAuth error or
/// <c>rate_limited</c>).</summary>
public static class AuthTelemetry
{
    public const string MeterName = "Tevrin.Auth";

    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Issued = Meter.CreateCounter<long>("tevrin.auth.tokens_issued", description: "Access tokens issued.");
    private static readonly Counter<long> Refused = Meter.CreateCounter<long>("tevrin.auth.tokens_refused", description: "Token requests refused, by reason.");

    public static void TokenIssued() => Issued.Add(1);

    public static void TokenRefused(string reason) => Refused.Add(1, new KeyValuePair<string, object?>("reason", reason));
}
