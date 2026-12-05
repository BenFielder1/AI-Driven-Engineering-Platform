using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Tevrin.Hosting;

/// <summary>NFR-OBS: tracing and metrics (OpenTelemetry). The console exporter is on only when
/// <c>Telemetry:ConsoleExporter=true</c> (Development).</summary>
public static class TelemetrySetup
{
    public const string ConsoleExporterKey = "Telemetry:ConsoleExporter";

    public static IHostApplicationBuilder AddTevrinTelemetry(this IHostApplicationBuilder builder, TevrinHostingOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(options);

        var consoleExporter = builder.Configuration.GetValue(ConsoleExporterKey, false);
        var paths = new SensitivePaths(options.SensitivePathPrefixes);
        builder.Services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(options.ServiceName))
            .WithTracing(tracing =>
            {
                foreach (var source in options.TraceSources)
                {
                    tracing.AddSource(source);
                }

                tracing
                    .AddAspNetCoreInstrumentation(o =>
                    {
                        o.Filter = ctx => !ctx.Request.Path.StartsWithSegments(options.HealthPathPrefix);
                        // Credential routes (approval links, FR-48, NFR-SEC): spans record the redacted path.
                        o.EnrichWithHttpRequest = (activity, request) => TracePaths.Redact(paths, activity, request);
                        o.EnrichWithHttpResponse = (activity, response) => TracePaths.Redact(paths, activity, response.HttpContext.Request);
                    })
                    .AddHttpClientInstrumentation(o =>
                    {
                        if (options.TraceHttpClientRequest is { } filter)
                        {
                            o.FilterHttpRequestMessage = filter;
                        }
                    });
                options.ConfigureTracing?.Invoke(tracing);
                if (consoleExporter)
                {
                    tracing.AddConsoleExporter();
                }
            })
            .WithMetrics(metrics =>
            {
                metrics
                    .AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation();
                foreach (var meter in options.MeterSources)
                {
                    metrics.AddMeter(meter);
                }

                if (consoleExporter)
                {
                    metrics.AddConsoleExporter();
                }
            });
        return builder;
    }
}
