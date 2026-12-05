using OpenTelemetry.Trace;

namespace Tevrin.Hosting;

/// <summary>FR-431: what a host tells <see cref="HostingSetup.AddTevrinHosting"/> about itself.</summary>
public sealed class TevrinHostingOptions
{
    /// <summary>The OpenTelemetry service name (<c>tevrin-api</c>).</summary>
    public required string ServiceName { get; init; }

    /// <summary>The route prefix of the health endpoints (<c>/api/health</c>); their requests are not traced.</summary>
    public string HealthPathPrefix { get; init; } = "/api/health";

    /// <summary>The summary of the readiness operation in the host's OpenAPI document.</summary>
    public string ReadySummary { get; init; } = "Readiness: every ready check passes.";

    /// <summary>
    /// NFR-SEC: path prefixes whose next segment is a credential (<c>/api/approvals</c> → <c>/api/approvals/{token}</c>).
    /// Logs and spans record that segment as <see cref="SensitivePaths.Redacted"/>.
    /// </summary>
    public IReadOnlyList<string> SensitivePathPrefixes { get; init; } = [];

    /// <summary>The host's own <see cref="System.Diagnostics.ActivitySource"/> names to trace.</summary>
    public IReadOnlyList<string> TraceSources { get; init; } = [];

    /// <summary>The host's own <see cref="System.Diagnostics.Metrics.Meter"/> names to collect (FR-521's rule counters).</summary>
    public IReadOnlyList<string> MeterSources { get; init; } = [];

    /// <summary>Outgoing HTTP requests to trace; <see langword="null"/> traces all of them. Return <see langword="false"/>
    /// for requests whose URL is a credential (webhook URLs, NFR-SEC).</summary>
    public Func<HttpRequestMessage, bool>? TraceHttpClientRequest { get; init; }

    /// <summary>Extra tracing instrumentation (database drivers), added after the ASP.NET Core and HTTP client ones.</summary>
    public Action<TracerProviderBuilder>? ConfigureTracing { get; init; }

    /// <summary>The <c>errorCode</c> of a framework-produced error with this status (401 → <c>UNAUTHENTICATED</c>), or
    /// <see langword="null"/> for none. The host's error table owns the codes.</summary>
    public required Func<int, string?> DefaultErrorCodeFor { get; init; }
}
