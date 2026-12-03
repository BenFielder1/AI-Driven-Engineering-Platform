using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Tevrin.Hosting;

/// <summary>
/// FR-431: the one call a host makes for the shared concerns. Registers, in order: JSON console logging with the redacted
/// request scope, OpenTelemetry tracing and metrics, ProblemDetails with <c>errorCode</c> and <c>traceId</c>, and the
/// forwarded-headers settings. The host then calls <see cref="RequestLogScope.UseRequestLogScope"/> first in its pipeline
/// and <see cref="HealthEndpoints.MapHealthEndpoints(Microsoft.AspNetCore.Routing.IEndpointRouteBuilder)"/>.
/// </summary>
public static class HostingSetup
{
    public static IHostApplicationBuilder AddTevrinHosting(this IHostApplicationBuilder builder, TevrinHostingOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton(new SensitivePaths(options.SensitivePathPrefixes));

        // Logging: structured JSON to stdout (SPEC §8 NFR-OBS). The request scope (RequestId, RequestPath) comes from
        // UseRequestLogScope, with credentials in the path redacted (NFR-SEC).
        builder.Logging.AddTevrinJsonConsole();

        // Tracing and metrics (OpenTelemetry). Console exporter only when Telemetry:ConsoleExporter=true (Development).
        builder.AddTevrinTelemetry(options);

        // Errors: ProblemDetails with errorCode + traceId everywhere (§6).
        builder.Services.AddTevrinProblemDetails(options.DefaultErrorCodeFor);

        // Client IP, scheme and host behind one or more proxies (FR-105); the middleware itself is the
        // ASPNETCORE_FORWARDEDHEADERS_ENABLED switch.
        builder.Services.AddTevrinForwardedHeaders();
        return builder;
    }
}
