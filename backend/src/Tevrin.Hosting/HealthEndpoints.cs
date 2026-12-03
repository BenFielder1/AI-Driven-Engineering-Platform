using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Tevrin.Hosting;

/// <summary>Liveness and readiness probes (SPEC §6, §8 NFR-OBS) under the host's prefix
/// (<see cref="TevrinHostingOptions.HealthPathPrefix"/>). Public, no auth.</summary>
public static class HealthEndpoints
{
    /// <summary>Tag for health checks that gate readiness.</summary>
    public const string ReadyTag = "ready";

    /// <summary>Maps <c>{prefix}/live</c> and <c>{prefix}/ready</c> from the host's <see cref="TevrinHostingOptions"/>.</summary>
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var options = app.ServiceProvider.GetRequiredService<TevrinHostingOptions>();
        return app.MapHealthEndpoints(options.HealthPathPrefix, options.ReadySummary);
    }

    /// <summary>Maps <c>{prefix}/live</c> and <c>{prefix}/ready</c>.</summary>
    public static IEndpointRouteBuilder MapHealthEndpoints(this IEndpointRouteBuilder app, string prefix, string readySummary)
    {
        var group = app.MapGroup(prefix).WithTags("Health");

        group.MapGet("/live", GetLive)
            .WithName("GetHealthLive")
            .WithSummary("Liveness: the process is up. No dependency checks.");

        group.MapGet("/ready", GetReady)
            .WithName("GetHealthReady")
            .WithSummary(readySummary)
            .Produces<HealthResponse>(StatusCodes.Status503ServiceUnavailable);

        return app;
    }

    private static Ok<HealthResponse> GetLive() =>
        TypedResults.Ok(new HealthResponse(HealthState.Healthy, []));

    private static async Task<Results<Ok<HealthResponse>, JsonHttpResult<HealthResponse>>> GetReady(
        HealthCheckService healthChecks, CancellationToken cancellationToken)
    {
        var report = await healthChecks.CheckHealthAsync(
            registration => registration.Tags.Contains(ReadyTag), cancellationToken);

        var body = new HealthResponse(
            ToState(report.Status),
            [.. report.Entries.Select(e => new HealthCheckEntry(e.Key, ToState(e.Value.Status), e.Value.Description))]);

        return report.Status == HealthStatus.Unhealthy
            ? TypedResults.Json(body, statusCode: StatusCodes.Status503ServiceUnavailable)
            : TypedResults.Ok(body);
    }

    private static HealthState ToState(HealthStatus status) => status switch
    {
        HealthStatus.Healthy => HealthState.Healthy,
        HealthStatus.Degraded => HealthState.Degraded,
        _ => HealthState.Unhealthy,
    };
}

[JsonConverter(typeof(JsonStringEnumConverter<HealthState>))]
public enum HealthState
{
    Healthy,
    Degraded,
    Unhealthy,
}

public sealed record HealthResponse(HealthState Status, IReadOnlyList<HealthCheckEntry> Checks);

public sealed record HealthCheckEntry(string Name, HealthState Status, string? Description);
