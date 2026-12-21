using System.Net;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Tools;

namespace Tevrin.Engine.Runtime.Rules;

/// <summary>How a data source run ended.</summary>
public enum DataSourceOutcome
{
    Completed = 0,

    /// <summary>A request answered with a status it lists as "not found" (<c>FETCH_NOT_FOUND</c>, or the official code).</summary>
    NotFound = 1,

    /// <summary>A request timed out or failed after its retries, answered with another non-2xx status, was over 2 MB or
    /// wasn't JSON, or the host couldn't be reached (<c>FETCH_UNAVAILABLE</c>, or the official code).</summary>
    Unavailable = 2,

    /// <summary>The address isn't allowed: nothing was sent (<c>TOOL_CALL_BLOCKED</c>).</summary>
    Blocked = 3,

    /// <summary>A secret it needs has no value, or isn't confirmed for the host: nothing was sent (<c>SECRET_REQUIRED</c>).</summary>
    SecretRequired = 4,

    /// <summary>A formula failed (<c>FORMULA_EVAL</c>, <c>FORMULA_LIMIT</c>).</summary>
    FormulaFailed = 5,

    /// <summary>The run's data made a request that may not be sent: a param of <c>.</c> or <c>..</c>, or a filled URL that
    /// is too long or invalid (<c>VALIDATION</c>; nothing sent).</summary>
    Refused = 6,
}

/// <summary>
/// What a data source run did: its outcome, the output artefact (completed), the stage error code and message otherwise
/// (never a secret value), each request as recorded (redacted, §4.107 rule 6), the formula steps and the tester's trace.
/// </summary>
public sealed record DataSourceResult(DataSourceOutcome Outcome, string? Output, string? ErrorCode, string Message)
{
    public IReadOnlyList<HttpToolCallDetail> Calls { get; init; } = [];

    public int Steps { get; init; }

    public IReadOnlyList<RuleTraceEntry> Trace { get; init; } = [];

    public FormulaError? FormulaError { get; init; }
}

/// <summary>Where a data source's secrets come from: the lookup, and whether each value must be confirmed for the request's
/// host (a user pack's, §4.122) or not (an official pack's, set by the operator, FR-517).</summary>
public sealed record DataSourceSecrets(PackSecretLookup Lookup, bool ConfirmHosts);

/// <summary>
/// FR-516, FR-517, §4.107, §4.120 (1.0.0): runs a data source. Its requests go out in order, each <c>GET</c> built from the
/// formulas (<see cref="FetchEvaluation"/>) and sent under the HTTP tools' rules: the secrets it names resolved by name, a
/// user pack's each confirmed for the request's host (else <c>SECRET_REQUIRED</c>, nothing sent); the host checked before
/// connecting (<see cref="HttpAddressCheck"/>: a denied or non-public address is <c>TOOL_CALL_BLOCKED</c>, nothing sent);
/// the request sent to the checked addresses only, no redirect followed, 10 s per attempt, retried twice on a timeout or a
/// 5xx, the response read up to 2 MB. A status the request lists as "not found" is <c>FETCH_NOT_FOUND</c>; any other
/// failure is <c>FETCH_UNAVAILABLE</c> (each mapped through an official rule's <c>error_codes</c>). Each response is parsed
/// as JSON for the next requests and the shape. Logs name the rule, request and host only.
/// </summary>
public sealed partial class DataSourceRunner(
    IHostAddressResolver resolver,
    IHttpToolTransport transport,
    IOptions<HttpToolOptions> options,
    TimeProvider time,
    ILogger<DataSourceRunner> logger)
{
    /// <summary>FR-516: the largest response a data source reads.</summary>
    public const int MaxResponseBytes = 2 * 1024 * 1024;

    public async Task<DataSourceResult> RunAsync(
        FetchRule rule,
        JsonElement inputs,
        IReadOnlyDictionary<string, FormulaValue>? place,
        DataSourceSecrets secrets,
        CancellationToken cancellationToken,
        RuleEvaluationOptions? evaluationOptions = null)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(secrets);
        var evaluation = FetchEvaluation.Start(rule, inputs, place, cancellationToken, evaluationOptions);
        var calls = new List<HttpToolCallDetail>();
        var secretValues = new List<string>();
        DataSourceResult Ended(DataSourceOutcome outcome, string? code, string message, string? output = null) =>
            new(outcome, output is null ? null : Mask(output, secretValues), code, Mask(message, secretValues))
            {
                Calls = calls,
                Steps = evaluation.Steps,
                Trace = MaskTrace(evaluation.Trace, secretValues),
                FormulaError = evaluation.Error is { } e ? e with { Message = Mask(e.Message, secretValues) } : null,
            };
        DataSourceResult FormulaFailed() => evaluation.Refused is { } refused
            ? Ended(DataSourceOutcome.Refused, EngineErrorCodes.Validation, refused)
            : Ended(DataSourceOutcome.FormulaFailed, evaluation.Error!.Code, evaluation.ErrorMessage!);

        if (evaluation.Error is not null)
        {
            return FormulaFailed();
        }

        var values = await secrets.Lookup(rule.SecretNames, cancellationToken);
        secretValues.AddRange(values.Values.Select(v => v.Value).Where(v => v.Length > 0));
        for (var i = 0; i < rule.Requests.Count; i++)
        {
            var request = rule.Requests[i];
            var sent = await SendRequestAsync(rule, request, evaluation.Plan, i, values, secrets, calls, Ended, cancellationToken);
            if (sent.Ended is { } ended)
            {
                return ended;
            }

            if (sent.Evaluation)
            {
                return FormulaFailed();
            }

            var response = sent.Response!;
            if (sent.NotFound && request.Fallback is { } fallback)
            {
                // FR-619: the request answered "not found": its fallback is sent instead, and its answer takes the name.
                var again = await SendRequestAsync(rule, fallback, evaluation.PlanFallback, i, values, secrets, calls, Ended, cancellationToken);
                if (again.Ended is { } stopped)
                {
                    return stopped;
                }

                if (again.Evaluation)
                {
                    return FormulaFailed();
                }

                (response, sent) = (again.Response!, again);
            }

            if (sent.NotFound)
            {
                return Ended(DataSourceOutcome.NotFound, rule.ErrorCodes?.NotFound ?? EngineErrorCodes.FetchNotFound,
                    $"Data source '{rule.Key}' request '{request.Name}' found nothing (HTTP {response.Status}).");
            }

            var problemText = response.TooLarge ? $"the response is larger than {MaxResponseBytes / (1024 * 1024)} MB"
                : response.Status is < 200 or > 299 ? $"the host answered HTTP {response.Status}"
                : !evaluation.AddResponse(request.Name, Mask(Encoding.UTF8.GetString(response.Body), secretValues)) ? "the response isn't JSON"
                : null;
            if (problemText is not null)
            {
                return Ended(DataSourceOutcome.Unavailable, Unavailable(rule), $"Data source '{rule.Key}' request '{request.Name}': {problemText}.");
            }
        }

        // FR-619, FR-620: fail_when, over the inputs and every response, before the shape: the first that holds, as its error.
        if (evaluation.Failure() is { } failure)
        {
            return failure.Error == FetchFailure.NotFound
                ? Ended(DataSourceOutcome.NotFound, rule.ErrorCodes?.NotFound ?? EngineErrorCodes.FetchNotFound, failure.Message)
                : Ended(DataSourceOutcome.Unavailable, Unavailable(rule), failure.Message);
        }

        if (evaluation.Error is not null)
        {
            return FormulaFailed();
        }

        var output = evaluation.Output();
        return output is null ? FormulaFailed() : Ended(DataSourceOutcome.Completed, null, string.Empty, output);
    }

    /// <summary>How one request (or its fallback) went: the run ended (<see cref="Ended"/>), a formula failed
    /// (<see cref="Evaluation"/>), or it answered (<see cref="Response"/>, <see cref="NotFound"/> when the status is one it
    /// lists as "not found").</summary>
    private sealed record Sent(DataSourceResult? Ended, bool Evaluation, HttpToolResponse? Response, bool NotFound);

    /// <summary>
    /// FR-516, FR-619: plans and sends one request to its own base (or the data source's): the base resolved (a secret's
    /// value) and checked, the filled URL checked, the secrets it names confirmed for its host, the host checked before
    /// connecting; then sent, recorded in <paramref name="calls"/>.
    /// </summary>
    private async Task<Sent> SendRequestAsync(
        FetchRule rule,
        FetchRequest request,
        Func<int, string, FetchRequestPlan?> plan,
        int index,
        IReadOnlyDictionary<string, PackSecretValue> values,
        DataSourceSecrets secrets,
        List<HttpToolCallDetail> calls,
        Func<DataSourceOutcome, string?, string, string?, DataSourceResult> ended,
        CancellationToken cancellationToken)
    {
        var fetchBase = rule.BaseOf(request);
        if (fetchBase.Secret is { } baseSecret && !values.ContainsKey(baseSecret))
        {
            return new Sent(SecretMissing(rule, secrets, ended, $"Data source '{rule.Key}': the secret '{baseSecret}' has no value."), false, null, false);
        }

        var baseUrl = fetchBase.Secret is { } name ? values[name].Value : fetchBase.Url!;
        if (BaseProblem(baseUrl) is { } baseProblem)
        {
            // Only a secret base can be unusable: a fixed one was checked when the rule was saved.
            return new Sent(baseProblem.Blocked
                ? ended(DataSourceOutcome.Blocked, EngineErrorCodes.ToolCallBlocked, $"Data source '{rule.Key}': {baseProblem.Message}", null)
                : ended(DataSourceOutcome.Unavailable, Unavailable(rule), $"Data source '{rule.Key}': {baseProblem.Message}", null), false, null, false);
        }

        if (plan(index, baseUrl) is not { } planned)
        {
            return new Sent(null, true, null, false);
        }

        if (planned.Url.Length > HttpToolRules.MaxUrlLength)
        {
            return new Sent(ended(DataSourceOutcome.Refused, EngineErrorCodes.Validation,
                $"Data source '{rule.Key}' request '{request.Name}': the filled URL is {planned.Url.Length} characters; at most {HttpToolRules.MaxUrlLength} are allowed.", null), false, null, false);
        }

        var (url, problem) = HttpToolRules.ParseUrl(planned.Url);
        if (url is null || !Uri.TryCreate(planned.Url, UriKind.Absolute, out var absolute) || absolute.Port != HttpToolRules.HttpsPort)
        {
            return new Sent(ended(DataSourceOutcome.Refused, EngineErrorCodes.Validation,
                $"Data source '{rule.Key}' request '{request.Name}': the filled URL isn't valid ({problem ?? "not an https URL"}).", null), false, null, false);
        }

        var host = url.Host.Trim('[', ']');
        var names = request.Headers.Select(h => h.Secret).Append(fetchBase.Secret).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
        var refusal = secrets.ConfirmHosts
            ? PackSecretHosts.Refusal(names, host, values)
            : names.FirstOrDefault(n => !values.ContainsKey(n)) is { } unset ? $"The secret '{unset}' has no value." : null;
        if (refusal is not null)
        {
            LogSecretRefused(logger, rule.Key, request.Name, host);
            return new Sent(SecretMissing(rule, secrets, ended, $"Data source '{rule.Key}' request '{request.Name}': {refusal}"), false, null, false);
        }

        var secretValues = values.Values.Select(v => v.Value).Where(v => v.Length > 0).ToList();
        var call = new HttpToolCallDetail("GET", HttpToolResults.Redact(absolute.AbsoluteUri, secretValues), RecordedHeaders(request.Headers))
        {
            SecretSources = PackSecretSources.Of(names, values), // FR-524: whose values, never the values
        };
        var (addresses, blockedReason, unreachable) = await HttpAddressCheck.CheckAsync(resolver, options.Value, time, host, url.LiteralAddress, cancellationToken);
        if (blockedReason is not null)
        {
            LogBlocked(logger, rule.Key, request.Name, host);
            calls.Add(call with { ErrorCode = EngineErrorCodes.ToolCallBlocked });
            return new Sent(ended(DataSourceOutcome.Blocked, EngineErrorCodes.ToolCallBlocked, $"Data source '{rule.Key}' request '{request.Name}': {blockedReason}", null), false, null, false);
        }

        if (addresses is null)
        {
            calls.Add(call with { ErrorCode = HttpToolResults.Unreachable });
            return new Sent(ended(DataSourceOutcome.Unavailable, Unavailable(rule), $"Data source '{rule.Key}' request '{request.Name}': {unreachable}", null), false, null, false);
        }

        var headers = request.Headers.ToDictionary(h => h.Name, h => h.Secret is { } s ? values[s].Value : h.Text!, StringComparer.OrdinalIgnoreCase);
        var (response, attempts, failure) = await SendAsync(rule.Key, request.Name, host, absolute, headers, addresses, cancellationToken);
        calls.Add(call with { Status = response?.Status, Attempts = attempts, ErrorCode = failure is null ? null : HttpToolResults.Unreachable });
        if (response is null)
        {
            return new Sent(ended(DataSourceOutcome.Unavailable, Unavailable(rule), $"Data source '{rule.Key}' request '{request.Name}': {failure}", null), false, null, false);
        }

        return new Sent(null, false, response, planned.NotFound.Contains(response.Status));
    }

    /// <summary>
    /// A secret with no value (or, for a user pack, not confirmed for the host): <c>SECRET_REQUIRED</c>, nothing sent. For an
    /// official pack an unset secret is the operator's missing setting, so it maps through <c>error_codes.unavailable</c>
    /// (the markets desk's missing Alpaca keys stay <c>MARKET_DATA_UNAVAILABLE</c>, FR-517).
    /// </summary>
    private static DataSourceResult SecretMissing(
        FetchRule rule, DataSourceSecrets secrets, Func<DataSourceOutcome, string?, string, string?, DataSourceResult> ended, string message) =>
        !secrets.ConfirmHosts && rule.ErrorCodes?.Unavailable is { } code
            ? ended(DataSourceOutcome.Unavailable, code, message, null)
            : ended(DataSourceOutcome.SecretRequired, EngineErrorCodes.SecretRequired, message, null);

    /// <summary>Why a base URL (a secret's value) can't be used: a literal address that isn't public is blocked; anything
    /// else that isn't an https URL with a host is unusable. Never quotes the value.</summary>
    private static (bool Blocked, string Message)? BaseProblem(string baseUrl)
    {
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host))
        {
            return (false, "the base URL isn't an https URL.");
        }

        if (IPAddress.TryParse(uri.Host.Trim('[', ']'), out var literal) && !HttpToolAddresses.IsPublic(literal))
        {
            return (true, "the base URL's address isn't public, so no request was sent.");
        }

        return HttpToolRules.ParseUrl(baseUrl.TrimEnd('/') + "/").Url is null ? (false, "the base URL isn't usable.") : null;
    }

    /// <summary>§4.120, §4.107 rule 6: <paramref name="text"/> with each secret value (as written and as JSON writes it)
    /// replaced by <see cref="SecretRedaction.Mask"/>.</summary>
    internal static string Mask(string text, IReadOnlyCollection<string> secrets)
    {
        if (secrets.Count == 0)
        {
            return text;
        }

        var forms = secrets.SelectMany(v => new[] { v, JsonEncodedText.Encode(v, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).ToString(), JsonEncodedText.Encode(v).ToString() })
            .Where(v => v.Length > 0).Distinct(StringComparer.Ordinal).OrderByDescending(v => v.Length);
        foreach (var form in forms)
        {
            text = text.Replace(form, SecretRedaction.Mask, StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>The tester's trace with secret values masked in each value and error.</summary>
    private static IReadOnlyList<RuleTraceEntry> MaskTrace(IReadOnlyList<RuleTraceEntry> trace, List<string> secrets) =>
        secrets.Count == 0 ? trace : [.. trace.Select(t => t with
        {
            Value = t.Value is { } v && Mask(v.ToJsonString(), secrets) is var masked && masked != v.ToJsonString() ? FormulaValue.FromJson(masked) : t.Value,
            Error = t.Error is { } e ? e with { Message = Mask(e.Message, secrets) } : null,
        })];

    /// <summary>The stage error code of an unavailable source: the official rule's own, else <c>FETCH_UNAVAILABLE</c>.</summary>
    private static string Unavailable(FetchRule rule) => rule.ErrorCodes?.Unavailable ?? EngineErrorCodes.FetchUnavailable;

    private static Dictionary<string, string> RecordedHeaders(IReadOnlyList<FetchHeader> headers) =>
        headers.OrderBy(h => h.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(
            h => h.Name, h => h.Secret is not null || HttpToolRules.IsCredentialHeader(h.Name) ? HttpToolRules.Redacted : h.Text!, StringComparer.OrdinalIgnoreCase);

    /// <summary>One request, 10 s per attempt, retried twice on a timeout or a 5xx: the response (the last 5xx included),
    /// the attempts, or why there is none.</summary>
    private async Task<(HttpToolResponse? Response, int Attempts, string? Failure)> SendAsync(
        string rule, string requestName, string host, Uri url, IReadOnlyDictionary<string, string> headers, IReadOnlyList<IPAddress> addresses, CancellationToken cancellationToken)
    {
        const int attempts = 1 + HttpToolRules.GetRetries;
        for (var attempt = 1; ; attempt++)
        {
            var last = attempt >= attempts;
            using var timeout = new CancellationTokenSource(HttpToolRules.Timeout, time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
            HttpToolResponse response;
            try
            {
                using var message = Request(url, headers);
                response = await transport.SendAsync(message, addresses, MaxResponseBytes, linked.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (!last)
                {
                    continue;
                }

                LogUnavailable(logger, rule, requestName, host, attempt);
                return (null, attempt, $"the host didn't answer within 10 seconds ({attempt} attempts)");
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                LogUnavailable(logger, rule, requestName, host, attempt);
                return (null, attempt, "the host couldn't be reached");
            }

            if (response.Status >= 500 && !last)
            {
                continue;
            }

            return (response, attempt, null);
        }
    }

    private static HttpRequestMessage Request(Uri url, IReadOnlyDictionary<string, string> headers)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url) { Version = HttpVersion.Version11 };
        foreach (var (name, value) in headers)
        {
            request.Headers.TryAddWithoutValidation(name, value);
        }

        if (!request.Headers.Contains("User-Agent"))
        {
            request.Headers.TryAddWithoutValidation("User-Agent", "Tevrin-DataSource/1.0");
        }

        if (!request.Headers.Contains("Accept"))
        {
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
        }

        return request;
    }

    // NFR-SEC: the rule, request and host only; never the URL, headers, secrets or body.
    [LoggerMessage(Level = LogLevel.Warning, Message = "Data source {Rule} request {Request} blocked: host {Host} isn't allowed")]
    private static partial void LogBlocked(ILogger logger, string rule, string request, string host);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Data source {Rule} request {Request}: a secret isn't set or confirmed for host {Host}; nothing was sent")]
    private static partial void LogSecretRefused(ILogger logger, string rule, string request, string host);

    [LoggerMessage(Level = LogLevel.Information, Message = "Data source {Rule} request {Request}: host {Host} unavailable after {Attempts} attempts")]
    private static partial void LogUnavailable(ILogger logger, string rule, string request, string host, int attempts);
}
