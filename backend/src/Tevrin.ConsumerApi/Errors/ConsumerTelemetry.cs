using System.Diagnostics.Metrics;

namespace Tevrin.ConsumerApi.Errors;

/// <summary>SPEC §8 Observability: consumer API requests by status and <c>errorCode</c>.</summary>
public static class ConsumerTelemetry
{
    public const string MeterName = "Tevrin.ConsumerApi";

    /// <summary>The span and log tag naming the host (<c>consumer</c>).</summary>
    public const string HostTag = "tevrin.host";

    /// <summary>The span and log tag naming the developer app.</summary>
    public const string AppTag = "tevrin.app_id";

    /// <summary>The span and log tag naming the pack (its slug).</summary>
    public const string PackTag = "tevrin.pack";

    private static readonly Meter Meter = new(MeterName);
    private static readonly Counter<long> Requests = Meter.CreateCounter<long>("tevrin.consumer.requests", description: "Consumer API requests, by status and errorCode.");

    /// <summary>Counts every request under <c>/v1</c> when its answer is complete.</summary>
    public static IApplicationBuilder UseConsumerRequestCounter(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            try
            {
                await next(context);
            }
            finally
            {
                if (context.Request.Path.StartsWithSegments("/v1", StringComparison.OrdinalIgnoreCase))
                {
                    Requests.Add(
                        1,
                        new KeyValuePair<string, object?>("status", context.Response.StatusCode),
                        new KeyValuePair<string, object?>("errorCode", context.Items[ConsumerProblems.ErrorCodeItem] as string ?? string.Empty));
                }
            }
        });
}
