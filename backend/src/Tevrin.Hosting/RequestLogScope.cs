using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Tevrin.Hosting;

/// <summary>
/// NFR-SEC: request paths as they may be logged or traced. A route that carries a bearer credential in its path (the
/// one-click approval route <c>/api/approvals/{token}</c>, FR-48) is listed as a prefix, and the segment after it is
/// replaced with <see cref="Redacted"/>.
/// </summary>
public sealed class SensitivePaths
{
    public const string Redacted = "[redacted]";

    private readonly PathString[] _prefixes;

    public SensitivePaths(IEnumerable<string> prefixes)
    {
        ArgumentNullException.ThrowIfNull(prefixes);
        _prefixes = [.. prefixes.Select(p => new PathString(p))];
    }

    /// <summary>Whether <paramref name="path"/> carries a credential.</summary>
    public bool IsSensitive(PathString path) =>
        _prefixes.Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase, out var rest) && rest.HasValue && rest.Value != "/");

    /// <summary><paramref name="path"/> with the credential segment replaced: <c>/api/approvals/[redacted]</c> (plus any sub-path).</summary>
    public string Redact(PathString path)
    {
        foreach (var prefix in _prefixes)
        {
            if (!path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase, out var matched, out var rest) || !rest.HasValue || rest.Value == "/")
            {
                continue;
            }

            var afterToken = rest.Value!.IndexOf('/', 1);
            return matched.ToString() + "/" + Redacted + (afterToken < 0 ? string.Empty : rest.Value[afterToken..]);
        }

        return path.ToString();
    }
}

/// <summary>
/// NFR-OBS / NFR-SEC: the per-request log scope (<c>RequestId</c>, <c>RequestPath</c>) every log entry of a request carries.
/// ASP.NET Core's own hosting scope records the raw path, which for a credential route is a secret, so it is turned off
/// (<see cref="AddRedactedRequestScope"/>) and replaced by this one, with the path from <see cref="SensitivePaths.Redact"/>.
/// </summary>
public static class RequestLogScope
{
    public const string RequestIdKey = "RequestId";
    public const string RequestPathKey = "RequestPath";

    /// <summary>The logger category whose scope (and request start/finish logs) carry the raw request path.</summary>
    public const string HostingDiagnosticsCategory = "Microsoft.AspNetCore.Hosting.Diagnostics";

    /// <summary>Structured JSON console logs (SPEC §8 NFR-OBS) with scopes and UTC timestamps, and the redacted request
    /// scope in place of the hosting one.</summary>
    public static ILoggingBuilder AddTevrinJsonConsole(this ILoggingBuilder logging)
    {
        ArgumentNullException.ThrowIfNull(logging);
        logging.ClearProviders();
        logging.AddJsonConsole(options =>
        {
            options.IncludeScopes = true;
            options.UseUtcTimestamp = true;
            options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
        });
        return logging.AddRedactedRequestScope();
    }

    /// <summary>Turns off the hosting request scope (it is created only when its category is enabled).</summary>
    public static ILoggingBuilder AddRedactedRequestScope(this ILoggingBuilder logging) =>
        logging.AddFilter(HostingDiagnosticsCategory, LogLevel.None);

    /// <summary>Opens the redacted request scope; register first, so every later log entry of the request carries it.</summary>
    public static IApplicationBuilder UseRequestLogScope(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var paths = app.ApplicationServices.GetService<SensitivePaths>() ?? new SensitivePaths([]);
        return app.Use(async (context, next) =>
        {
            var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(RequestLogScope));
            using (logger.BeginScope(new Dictionary<string, object?>
            {
                [RequestIdKey] = context.TraceIdentifier,
                [RequestPathKey] = paths.Redact(context.Request.PathBase.Add(context.Request.Path)),
            }))
            {
                await next(context);
            }
        });
    }
}

/// <summary>NFR-SEC: request spans of a credential route record the redacted path, never the credential (FR-48).</summary>
public static class TracePaths
{
    private static readonly string[] PathTags = ["url.path", "url.full", "http.target", "http.url"];

    public static void Redact(SensitivePaths paths, Activity activity, HttpRequest request)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(activity);
        ArgumentNullException.ThrowIfNull(request);
        if (!paths.IsSensitive(request.Path))
        {
            return;
        }

        var raw = request.Path.ToString();
        var redacted = paths.Redact(request.Path);
        foreach (var tag in PathTags)
        {
            if (activity.GetTagItem(tag) is string value && value.Contains(raw, StringComparison.Ordinal))
            {
                activity.SetTag(tag, value.Replace(raw, redacted, StringComparison.Ordinal));
            }
        }

        if (activity.DisplayName.Contains(raw, StringComparison.Ordinal))
        {
            activity.DisplayName = activity.DisplayName.Replace(raw, redacted, StringComparison.Ordinal);
        }
    }
}
