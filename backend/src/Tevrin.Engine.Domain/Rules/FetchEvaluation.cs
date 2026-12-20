using System.Text.Json;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>FR-516: one request ready to send: its name, the absolute URL (<c>base</c> + the filled path), its headers (the
/// secrets still named, not resolved) and its "not found" statuses.</summary>
public sealed record FetchRequestPlan(string Name, string Url, IReadOnlyList<FetchHeader> Headers, IReadOnlyList<int> NotFound);

/// <summary>
/// FR-516, FR-521 (1.0.0, §4.120): the pure half of a data source run, which the runtime interleaves with its requests:
/// <see cref="Plan"/> fills request <c>i</c>'s path from its params (formulas over the inputs and the responses so far,
/// percent-encoded); <see cref="AddResponse"/> parses a response as JSON and adds it under the request's name;
/// <see cref="Output"/> writes the <c>shape</c> (or, without one, <c>{ &lt;name&gt;: &lt;response&gt; … }</c>) in the rule's
/// format. All formulas share one budget. A formula error stops it (<see cref="Error"/>, a stage error); nothing throws but
/// cancellation.
/// </summary>
public sealed class FetchEvaluation
{
    private readonly FetchRule _rule;
    private readonly RuleRun _run;
    private readonly List<KeyValuePair<string, FormulaValue>> _responses = [];

    private FetchEvaluation(FetchRule rule, RuleRun run, FormulaError? error)
    {
        _rule = rule;
        _run = run;
        Error = error;
    }

    /// <summary>The formula error that stopped the run, or <c>null</c>.</summary>
    public FormulaError? Error { get; private set; }

    /// <summary>§4.120: why a request was refused before it was built (a param of <c>.</c> or <c>..</c>), or <c>null</c>.
    /// Run data, not the definition, so it is a stage error (<c>VALIDATION</c>), not a save diagnostic.</summary>
    public string? Refused { get; private set; }

    public int Steps => _run.Steps;

    public IReadOnlyList<RuleTraceEntry> Trace => _run.Trace;

    /// <summary>The run's stage error message for a formula error: <c>&lt;rule key&gt;: &lt;error&gt;</c>.</summary>
    public string? ErrorMessage => Error is null ? null : $"{_rule.Key}: {Error}";

    public static FetchEvaluation Start(
        FetchRule rule, JsonElement inputs, IReadOnlyDictionary<string, FormulaValue>? place, CancellationToken cancellationToken, RuleEvaluationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(rule);
        var (run, error) = RuleRun.Start(rule, inputs, place, cancellationToken, options);
        return new FetchEvaluation(rule, run, error);
    }

    /// <summary>Request <paramref name="index"/> against <paramref name="baseUrl"/> (the fixed base or the secret's value), or
    /// <c>null</c> when a param's formula fails (<see cref="Error"/>).</summary>
    public FetchRequestPlan? Plan(int index, string baseUrl) =>
        PlanRequest(_rule.Requests[index], string.Create(System.Globalization.CultureInfo.InvariantCulture, $"requests[{index}]"), baseUrl);

    /// <summary>FR-619: request <paramref name="index"/>'s fallback against <paramref name="baseUrl"/> (its own base, or the
    /// data source's), or <c>null</c> when a param's formula fails.</summary>
    public FetchRequestPlan? PlanFallback(int index, string baseUrl) =>
        _rule.Requests[index].Fallback is { } fallback
            ? PlanRequest(fallback, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"requests[{index}].fallback"), baseUrl)
            : throw new ArgumentOutOfRangeException(nameof(index), index, "The request has no fallback.");

    /// <summary>FR-619, FR-620: the first <c>fail_when</c> that holds (after every response is added), in order, with its
    /// message and error, else <c>null</c>; a formula error is <see cref="Error"/>.</summary>
    public FetchFailed? Failure()
    {
        if (Error is not null)
        {
            return null;
        }

        foreach (var failure in _rule.FailWhen)
        {
            FetchFailed? failed = null;
            if (!Guard(() => failed = _run.Holds(failure.When) ? new FetchFailed(Cut(_run.Message(failure.Message, failure.At + ".message")), failure.Error) : null))
            {
                return null;
            }

            if (failed is not null)
            {
                return failed;
            }
        }

        return null;
    }

    private static string Cut(string message) =>
        message.Length > CheckRuleEvaluator.MaxMessageLength ? message[..(CheckRuleEvaluator.MaxMessageLength - 1)] + "…" : message;

    private FetchRequestPlan? PlanRequest(FetchRequest request, string at, string baseUrl)
    {
        ArgumentNullException.ThrowIfNull(baseUrl);
        if (Error is not null)
        {
            return null;
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!Guard(() =>
        {
            foreach (var param in request.Params)
            {
                values[param.Name] = _run.Evaluate(param.Formula) switch
                {
                    FormulaString s => s.Value,
                    FormulaNumber n => MessageTemplate.Number(n.Value),
                    FormulaBoolean b => b.Value ? "true" : "false",
                    var other => throw RuleRun.Wrong(param.Formula, $"a param must be text, a number or true/false, not {other.KindName}"),
                };
            }
        }))
        {
            return null;
        }

        if (values.FirstOrDefault(v => HttpToolRules.IsDotSegment(v.Value)) is { Key: { } dotted } entry)
        {
            Refused = $"{_rule.Key}: {at}.params.{dotted} is '{entry.Value}', which a URL path or query can't take";
            return null;
        }

        var (path, missing) = HttpToolRules.Fill(request.Path, values);
        if (path is null)
        {
            Error = new FormulaError(FormulaErrorCodes.Eval, $"{at}.path: the placeholder {{{missing}}} has no param");
            return null;
        }

        return new FetchRequestPlan(request.Name, baseUrl.TrimEnd('/') + path, request.Headers, request.NotFound);
    }

    /// <summary>Adds request <paramref name="name"/>'s response; <c>false</c> when it isn't JSON a formula can read (a
    /// number a decimal can't hold included), which is <c>FETCH_UNAVAILABLE</c>.</summary>
    public bool AddResponse(string name, string body)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(body);
        FormulaValue value;
        try
        {
            value = FormulaValue.FromJson(body);
        }
        catch (FormatException)
        {
            return false;
        }

        _run.Set(name, value);
        _responses.Add(new KeyValuePair<string, FormulaValue>(name, value));
        return true;
    }

    /// <summary>The output artefact, or <c>null</c> when a formula fails (<see cref="Error"/>).</summary>
    public string? Output()
    {
        if (Error is not null)
        {
            return null;
        }

        string? output = null;
        return Guard(() => output = _rule.Shape is { } shape
            ? _run.Write(shape, _rule.Format)
            : RuleRun.Write(FormulaValue.FromMap(_responses), _rule.Format)) ? output : null;
    }

    private bool Guard(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (RuleStopException e)
        {
            Error = e.Error;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Error = new FormulaError(FormulaErrorCodes.Eval, e.Message);
        }

        return false;
    }
}
