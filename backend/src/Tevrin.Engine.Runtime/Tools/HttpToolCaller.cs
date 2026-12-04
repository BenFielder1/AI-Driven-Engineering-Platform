using System.Net;
using System.Text;
using System.Text.Json;
using Json.Schema;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Engine.Runtime.Tools;

/// <summary>What became of one HTTP tool call.</summary>
public enum HttpToolOutcomeKind
{
    /// <summary>A response came (any status, 3xx and non-2xx included): a result for the model.</summary>
    Response,

    /// <summary>The call failed without being blocked (bad arguments, a timeout, an unreachable host, a response over
    /// 256 KB): an error result for the model.</summary>
    Error,

    /// <summary>
    /// Refused before sending: the host isn't allowed (<c>TOOL_CALL_BLOCKED</c>: not public, or denied), or a secret the call
    /// needs has no value or isn't confirmed for the host (<c>SECRET_REQUIRED</c>, §4.122). A stage error at run time.
    /// </summary>
    Blocked,
}

/// <summary>
/// One HTTP tool call's outcome. <see cref="Body"/> is the response text, redacted of the call's secret values;
/// <see cref="Call"/> is the call as recorded (redacted). <see cref="ErrorCode"/> is a result code of
/// <see cref="HttpToolResults"/>, <c>TOOL_RESPONSE_TOO_LARGE</c> or (blocked) <c>TOOL_CALL_BLOCKED</c> or
/// <c>SECRET_REQUIRED</c>.
/// </summary>
public sealed record HttpToolOutcome(HttpToolOutcomeKind Kind, HttpToolCallDetail Call)
{
    public int? Status { get; init; }

    public string? ContentType { get; init; }

    public string Body { get; init; } = string.Empty;

    public string? ErrorCode { get; init; }

    public string Message { get; init; } = string.Empty;

    /// <summary>The call's secret values, redacted from <see cref="ResultJson"/>.</summary>
    internal IReadOnlyCollection<string> SecretValues { get; init; } = [];

    /// <summary>The result JSON the model gets (inside the data block): <c>{ status, body }</c> or <c>{ error, message }</c>,
    /// redacted once built (§4.107 rule 6).</summary>
    public string ResultJson => HttpToolResults.RedactJson(
        Kind == HttpToolOutcomeKind.Response
            ? HttpToolResults.Response(Status!.Value, ContentType, Body)
            : HttpToolResults.Error(ErrorCode ?? HttpToolResults.Unreachable, Message),
        SecretValues);
}

/// <summary>The values of the named pack secrets a call needs, with their confirmed hosts (a name with no value is left
/// out).</summary>
public delegate Task<IReadOnlyDictionary<string, PackSecretValue>> PackSecretLookup(IReadOnlyCollection<string> names, CancellationToken cancellationToken);

/// <summary>
/// FR-456, FR-457, §4.107 (1.0.0): runs one call of a user pack's HTTP tool, for an agent (<see cref="HttpAgentTool"/>) and
/// for a tool test alike. In order: the arguments against the input schema (rule 1); the request (<see cref="HttpToolRules.Plan"/>);
/// the secrets, by name, at call time, each with a value confirmed for the request's host (§4.122, else
/// <c>SECRET_REQUIRED</c>); the host, resolved once, every address public (rule 2, unless
/// <see cref="HttpToolOptions.AllowPrivateNetworks"/>), denied hosts refused; then the request to the checked addresses
/// through <see cref="IHttpToolTransport"/>, which never resolves again or follows a redirect (rule 3), 10 s per attempt,
/// the response read up to 256 KB, a <c>GET</c> retried twice on a timeout or a 5xx (rule 4). Secret values never reach
/// the log, the recorded call or the result.
/// </summary>
public sealed partial class HttpToolCaller(
    IHostAddressResolver resolver,
    IHttpToolTransport transport,
    IOptions<HttpToolOptions> options,
    TimeProvider time,
    ILogger<HttpToolCaller> logger)
{
    public async Task<HttpToolOutcome> CallAsync(UserPackTool tool, JsonElement arguments, PackSecretLookup secrets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tool);
        ArgumentNullException.ThrowIfNull(secrets);
        var started = time.GetTimestamp();
        var call = new HttpToolCallDetail(tool.Method, tool.Url, HttpToolRules.RecordedHeaders(tool.Headers));
        HttpToolOutcome Failed(string code, string message, IReadOnlyCollection<string>? redact = null) =>
            new(HttpToolOutcomeKind.Error, call with { ErrorCode = code, DurationMs = Elapsed(started) })
            {
                ErrorCode = code,
                Message = redact is null ? message : HttpToolResults.Redact(message, redact),
            };

        if (ArgumentProblem(tool.InputSchema, arguments) is { } invalid)
        {
            return Failed(HttpToolResults.InvalidArguments, invalid);
        }

        var plan = HttpToolRules.Plan(tool, arguments);
        if (plan.IsFailure)
        {
            return Failed(HttpToolResults.InvalidArguments, plan.Error!.Message);
        }

        HttpToolOutcome Blocked(string code, string message) =>
            new(HttpToolOutcomeKind.Blocked, call with { ErrorCode = code, DurationMs = Elapsed(started) }) { ErrorCode = code, Message = message };

        var values = await secrets(tool.SecretNames, cancellationToken);
        if (PackSecretHosts.Refusal(tool.SecretNames, plan.Value.Host, values) is { } refusal)
        {
            LogSecretRefused(logger, tool.Key, plan.Value.Host);
            return Blocked(EngineErrorCodes.SecretRequired, refusal);
        }

        var secretValues = values.Values.Select(v => v.Value).ToList();
        call = call with { Url = HttpToolResults.Redact(plan.Value.Url.AbsoluteUri, secretValues) };
        var headers = HttpToolRules.ResolveHeaders(tool.Headers, values.ToDictionary(v => v.Key, v => v.Value.Value, StringComparer.Ordinal));
        if (headers.IsFailure)
        {
            return Blocked(EngineErrorCodes.SecretRequired, headers.Error!.Message);
        }

        var (addresses, blocked, unreachable) = await AddressAsync(plan.Value, cancellationToken);
        if (blocked is not null)
        {
            LogBlocked(logger, tool.Key, plan.Value.Host);
            return Blocked(EngineErrorCodes.ToolCallBlocked, blocked);
        }

        if (addresses is null)
        {
            return Failed(HttpToolResults.Unreachable, unreachable!);
        }

        var outcome = await SendAsync(tool, plan.Value, headers.Value, addresses, call, secretValues, started, cancellationToken);
        return outcome with { SecretValues = secretValues };
    }

    private async Task<HttpToolOutcome> SendAsync(
        UserPackTool tool,
        HttpToolRequestPlan plan,
        IReadOnlyDictionary<string, string> headers,
        IReadOnlyList<IPAddress> addresses,
        HttpToolCallDetail call,
        IReadOnlyCollection<string> secretValues,
        long started,
        CancellationToken cancellationToken)
    {
        var attempts = plan.Method == "GET" ? 1 + HttpToolRules.GetRetries : 1;
        for (var attempt = 1; ; attempt++)
        {
            var last = attempt >= attempts;
            using var timeout = new CancellationTokenSource(HttpToolRules.Timeout, time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            HttpToolResponse response;
            try
            {
                using var request = Request(plan, headers);
                response = await transport.SendAsync(request, addresses, HttpToolRules.MaxResponseBytes, linked.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (!last)
                {
                    continue;
                }

                return Error(HttpToolResults.TimedOut, "The tool didn't answer within 10 seconds.", attempt);
            }
            catch (HttpRequestException ex)
            {
                LogUnreachable(logger, tool.Key, plan.Host, ex.HttpRequestError);
                return Error(HttpToolResults.Unreachable, "The tool's host couldn't be reached.", attempt);
            }
            catch (IOException)
            {
                // The connection broke while the response was read (HttpIOException included): the request may have arrived,
                // so it isn't retried, and it is a tool result, never a stage failure that would send it again.
                LogUnreachable(logger, tool.Key, plan.Host, HttpRequestError.ResponseEnded);
                return Error(HttpToolResults.Unreachable, "The connection to the tool's host broke before the response was read.", attempt);
            }

            if (response.Status >= 500 && !last)
            {
                continue;
            }

            var recorded = call with { Status = response.Status, Attempts = attempt, DurationMs = Elapsed(started) };
            if (response.TooLarge)
            {
                return new HttpToolOutcome(HttpToolOutcomeKind.Error, recorded with { ErrorCode = EngineErrorCodes.ToolResponseTooLarge })
                {
                    Status = response.Status,
                    ErrorCode = EngineErrorCodes.ToolResponseTooLarge,
                    Message = "The tool's response was larger than 256 KB.",
                };
            }

            return new HttpToolOutcome(HttpToolOutcomeKind.Response, recorded)
            {
                Status = response.Status,
                ContentType = response.ContentType,
                Body = HttpToolResults.Redact(Encoding.UTF8.GetString(response.Body), secretValues),
            };
        }

        HttpToolOutcome Error(string code, string message, int attempt) =>
            new(HttpToolOutcomeKind.Error, call with { ErrorCode = code, Attempts = attempt, DurationMs = Elapsed(started) })
            {
                ErrorCode = code,
                Message = message,
            };
    }

    /// <summary>
    /// §4.107 rule 2: the addresses the request may go to (a literal, or the host's addresses, all of which must be public;
    /// the transport tries them in order), or why the call is blocked, or why the host couldn't be resolved.
    /// </summary>
    private async Task<(IReadOnlyList<IPAddress>? Addresses, string? Blocked, string? Unreachable)> AddressAsync(HttpToolRequestPlan plan, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (HttpToolAddresses.IsDenied(plan.Host, settings.DeniedHosts))
        {
            return (null, $"The host '{plan.Host}' is denied on this instance.", null);
        }

        IPAddress[] addresses;
        if (plan.LiteralAddress is { } literal)
        {
            addresses = [literal];
        }
        else
        {
            try
            {
                using var timeout = new CancellationTokenSource(HttpToolRules.Timeout, time);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
                addresses = await resolver.ResolveAsync(plan.Host, linked.Token);
            }
            catch (Exception ex) when (ex is System.Net.Sockets.SocketException or ArgumentException
                || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                return (null, null, $"The host '{plan.Host}' couldn't be resolved.");
            }
        }

        if (addresses.Length == 0)
        {
            return (null, null, $"The host '{plan.Host}' couldn't be resolved.");
        }

        if (!settings.AllowPrivateNetworks && addresses.FirstOrDefault(a => !HttpToolAddresses.IsPublic(a)) is not null)
        {
            return (null, $"The host '{plan.Host}' resolves to an address that isn't public, so no request was sent.", null);
        }

        return (addresses, null, null);
    }

    private static HttpRequestMessage Request(HttpToolRequestPlan plan, IReadOnlyDictionary<string, string> headers)
    {
        var request = new HttpRequestMessage(new HttpMethod(plan.Method), plan.Url) { Version = HttpVersion.Version11 };
        if (plan.Body is { } body)
        {
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        foreach (var (name, value) in headers)
        {
            if (request.Headers.TryAddWithoutValidation(name, value))
            {
                continue;
            }

            // Content headers (e.g. Content-Type) belong to the body; without one they aren't sent.
            if (request.Content is { } content)
            {
                content.Headers.Remove(name);
                content.Headers.TryAddWithoutValidation(name, value);
            }
        }

        if (!request.Headers.Contains("User-Agent"))
        {
            request.Headers.TryAddWithoutValidation("User-Agent", "Tevrin-Tool/1.0");
        }

        return request;
    }

    /// <summary>§4.107 rule 1: why <paramref name="arguments"/> don't match the input schema, or <c>null</c>.</summary>
    public static string? ArgumentProblem(string inputSchema, JsonElement arguments)
    {
        ArgumentNullException.ThrowIfNull(inputSchema);
        if (arguments.ValueKind != JsonValueKind.Object)
        {
            return "The arguments must be a JSON object.";
        }

        JsonSchema schema;
        try
        {
            using var document = JsonDocument.Parse(inputSchema);
            // The schema keeps the elements it is built from, so build it from a clone that outlives the document.
            schema = JsonSchema.Build(document.RootElement.Clone(), new BuildOptions { SchemaRegistry = new SchemaRegistry() });
        }
        catch (Exception ex) when (ex is JsonException or JsonSchemaException or InvalidOperationException or ArgumentException or RefResolutionException)
        {
            return "The tool's input schema can't be used.";
        }

        try
        {
            var results = schema.Evaluate(arguments, new EvaluationOptions { OutputFormat = OutputFormat.List });
            if (results.IsValid)
            {
                return null;
            }

            var first = (results.Details ?? [])
                .Where(d => d.Errors is { Count: > 0 })
                .Select(d => $"{(string.IsNullOrEmpty(d.InstanceLocation.ToString()) ? "/" : d.InstanceLocation.ToString())}: {d.Errors!.Values.First()}")
                .FirstOrDefault();
            return "The arguments don't match the tool's input schema" + (first is null ? "." : $" ({first}).");
        }
        catch (Exception ex) when (ex is JsonSchemaException or InvalidOperationException or RefResolutionException)
        {
            return "The tool's input schema can't be used.";
        }
    }

    private long Elapsed(long started) => (long)time.GetElapsedTime(started).TotalMilliseconds;

    // NFR-SEC: the tool key and host only; never the URL, headers, arguments or body.
    [LoggerMessage(Level = LogLevel.Warning, Message = "HTTP tool {Tool} blocked: host {Host} isn't allowed")]
    private static partial void LogBlocked(ILogger logger, string tool, string host);

    [LoggerMessage(Level = LogLevel.Warning, Message = "HTTP tool {Tool}: a secret isn't set or confirmed for host {Host}; nothing was sent")]
    private static partial void LogSecretRefused(ILogger logger, string tool, string host);

    [LoggerMessage(Level = LogLevel.Information, Message = "HTTP tool {Tool}: host {Host} unreachable ({Reason})")]
    private static partial void LogUnreachable(ILogger logger, string tool, string host, HttpRequestError reason);
}
