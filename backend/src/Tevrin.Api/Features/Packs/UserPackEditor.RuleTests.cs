using System.Text.Json;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Rules;
using Tevrin.Infrastructure.Persistence;
using Tevrin.Platform.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-514, FR-515, FR-516 (1.0.0 M95): the rule tester for computations and data sources. A computation returns its
/// computed <c>output</c> (a <c>fail_when</c> message or formula error as its one finding; a wait as no output). A data
/// source on a saved example runs offline on the example's <c>responses</c>; on sample inputs it sends its requests for
/// real under the same rules as a run (the pack's secrets confirmed per host, the address checked before connecting): an
/// address that isn't allowed is 400 <c>TOOL_CALL_BLOCKED</c>, a secret with no value or not confirmed for the host 409
/// <c>SECRET_REQUIRED</c>; any other failure (<c>FETCH_NOT_FOUND</c>, <c>FETCH_UNAVAILABLE</c>, a formula error) is the
/// result's one finding. A real test is held to the tool tester's rate (429 <c>RATE_LIMITED</c>) and audited
/// (<c>PACK_RULE_TESTED</c>: rule, host, outcome; no inputs, responses or secret). FR-624: on a project copy, a data
/// source kept unchanged from the official pack is tested with the operator's secrets, as its runs are.
/// </summary>
internal sealed partial class UserPackEditor
{
    private static PackRuleTestResultDto TestCompute(string key, ComputeRule rule, JsonElement inputs, RuleExample? example, CancellationToken cancellationToken)
    {
        ComputeRuleResult result;
        try
        {
            result = RuleValidation.Test(rule, inputs, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var error = new FormulaError(FormulaErrorCodes.Eval, "The rule couldn't be evaluated.");
            result = new ComputeRuleResult(ComputeState.Failed, null, [], 0, []) { Error = error, Message = $"{key}: {error.Message}" };
        }

        IReadOnlyList<string> findings = result.State == ComputeState.Failed ? [result.Message ?? key] : [];
        var output = result.State == ComputeState.Completed ? result.Output : null;
        return TestResult(findings, output, result.Trace, result.Error, result.Steps, example);
    }

    /// <summary>FR-618: a template rule's test: its document as <c>output</c> (a JSON string), or its <c>RENDER_FAILED</c>
    /// message as the one finding. Pure: nothing is sent, nothing is stored.</summary>
    private static PackRuleTestResultDto TestRender(string key, RenderRule rule, JsonElement inputs, RuleExample? example, CancellationToken cancellationToken)
    {
        RenderRuleResult result;
        try
        {
            result = RuleValidation.Test(rule, inputs, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var error = new FormulaError(FormulaErrorCodes.Eval, "The template couldn't be filled in.");
            result = new RenderRuleResult(null, 0, []) { Error = error, Message = $"{key}: {ErrorCodes.RenderFailed}: {error.Message}" };
        }

        IReadOnlyList<string> findings = result.Completed ? [] : [result.Message!];
        var output = result.Output is { } text ? JsonSerializer.SerializeToElement(text) : (JsonElement?)null;
        var passed = example is null
            ? findings.Count == 0
            : findings.SequenceEqual(example.Findings, StringComparer.Ordinal) && RuleValidation.SameText(example.Output, result.Output);
        return new PackRuleTestResultDto(
            [], findings, output, UserPackRuleTrace.Of(result.Trace), ToDto(result.Error), result.LimitHit, result.Steps, example?.Findings, passed);
    }

    private async Task<Result<PackRuleTestResultDto>> TestFetchAsync(
        Guid projectId, Guid packId, string key, FetchRule rule, JsonElement inputs, RuleExample? example, string? keptFrom, CancellationToken cancellationToken)
    {
        if (example is not null)
        {
            var (findings, output) = RuleValidation.RunExample(rule, example, cancellationToken);
            return Result.Success(TestResult(findings, output, [], null, 0, example));
        }

        // FR-457's safeguards: the tool tester's per-user rate, an audit event for every attempt, and never a 500.
        if (!dataSourceTests.TryAcquire(currentUser.UserId?.ToString() ?? "anonymous"))
        {
            return Result.Failure<PackRuleTestResultDto>(new DomainError(ErrorCodes.RateLimited, "Too many attempts. Try again shortly."));
        }

        // FR-624: a copy's kept official data source is tested as it runs, with the operator's secrets for its official pack.
        var secrets = keptFrom is null
            ? new DataSourceSecrets((names, token) => PackSecretValues.LoadAsync(db, protectors, packId, names, token), ConfirmHosts: true)
            : new DataSourceSecrets(officialSecrets.LookupFor(keptFrom), ConfirmHosts: false);
        DataSourceResult result;
        try
        {
            result = await dataSources.RunAsync(rule, inputs, null, secrets, cancellationToken, new RuleEvaluationOptions { Trace = true });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogRuleTestFailed(logger, ex, key);
            result = new DataSourceResult(DataSourceOutcome.Unavailable, null, ErrorCodes.FetchUnavailable, $"Data source '{key}' failed unexpectedly.");
        }

        db.AddEvent(
            EventTypes.PackRuleTested,
            projectId,
            new
            {
                rule = key,
                host = rule.Hosts.Select(h => h.Host).FirstOrDefault(h => h is not null),
                hosts = rule.Hosts.Select(h => h.Host).OfType<string>().ToList(),
                outcome = result.Outcome.ToWire(),
                errorCode = result.ErrorCode,
            },
            currentUser.Actor,
            time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);

        switch (result.Outcome)
        {
            case DataSourceOutcome.Blocked:
                return Result.Failure<PackRuleTestResultDto>(new DomainError(ErrorCodes.ToolCallBlocked, result.Message));
            case DataSourceOutcome.SecretRequired:
                return Result.Failure<PackRuleTestResultDto>(new DomainError(ErrorCodes.SecretRequired, result.Message));
        }

        IReadOnlyList<string> found = result.Outcome == DataSourceOutcome.Completed ? [] : [$"{result.ErrorCode}: {result.Message}"];
        return Result.Success(TestResult(found, result.Output, result.Trace, result.FormulaError, result.Steps, null));
    }

    private static PackRuleTestResultDto TestResult(
        IReadOnlyList<string> findings, string? output, IReadOnlyList<RuleTraceEntry> trace, FormulaError? error, int steps, RuleExample? example)
    {
        var passed = example is null
            ? findings.Count == 0
            : findings.SequenceEqual(example.Findings, StringComparer.Ordinal) && RuleValidation.SameOutput(example.Output, output);
        return new PackRuleTestResultDto(
            [], findings, JsonOf(output), UserPackRuleTrace.Of(trace), ToDto(error), error?.Code == FormulaErrorCodes.Limit, steps, example?.Findings, passed);
    }
}
