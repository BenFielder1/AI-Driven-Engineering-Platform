using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Packs;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-513, FR-514 (1.0.0, M94): a user pack's rules and the rule tester. The rules are the engine's
/// (<see cref="UserPackRules.Check(string, string?, UserPackRuleType, string?, string?, CancellationToken)"/> on save, <see cref="RuleValidation"/> for examples and the tester). A save with a
/// definition problem is 400 <c>VALIDATION</c>, each problem under its field (<c>definition.checks[0].that</c>) as
/// <c>CODE (at n): message</c>; a save whose examples fail is kept and reported in <c>diagnostics</c>, and the pack can't
/// run or be published until they agree.
/// </summary>
internal sealed partial class UserPackEditor
{
    public Task<Result<IReadOnlyList<PackRuleDto>>> ListRulesAsync(Guid projectId, CancellationToken cancellationToken) =>
        ListUsedAsync(projectId, db.PackRules, ToDto, cancellationToken);

    public Task<Result<PackRuleDto>> GetRuleAsync(Guid projectId, string key, CancellationToken cancellationToken) =>
        GetUsedAsync(projectId, db.PackRules, key, ToDto, cancellationToken);

    public Task<Result<PackRuleDto>> CreateRuleAsync(Guid projectId, CreatePackRuleRequest request, CancellationToken cancellationToken) =>
        InPackTransactionAsync(() => CreateRuleCoreAsync(projectId, request, cancellationToken), cancellationToken);

    private async Task<Result<PackRuleDto>> CreateRuleCoreAsync(Guid projectId, CreatePackRuleRequest request, CancellationToken cancellationToken)
    {
        var pack = await NewComponentAsync(projectId, db.PackRules, PackComponentKind.Rule, request.Key, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<PackRuleDto>(pack.Error!);
        }

        var rule = new PackRule { PackId = pack.Value.Id, Key = request.Key! };
        if (Apply(rule, request.Type, request.Title, request.Definition, request.Examples, runs.OfficialNames(_copyOf), cancellationToken) is { } invalid)
        {
            return Result.Failure<PackRuleDto>(invalid);
        }

        db.PackRules.Add(rule);
        return await SavedUsedAsync(rule, ToDto, cancellationToken);
    }

    public async Task<Result<PackRuleDto>> UpdateRuleAsync(Guid projectId, string key, UpdatePackRuleRequest request, CancellationToken cancellationToken)
    {
        var rule = await FindAsync(projectId, db.PackRules, key, cancellationToken);
        if (rule.IsFailure)
        {
            return Result.Failure<PackRuleDto>(rule.Error!);
        }

        Expect(rule.Value, request.Version);
        return Apply(rule.Value, request.Type, request.Title, request.Definition, request.Examples, runs.OfficialNames(_copyOf), cancellationToken) is { } invalid
            ? Result.Failure<PackRuleDto>(invalid)
            : await SavedUsedAsync(rule.Value, ToDto, cancellationToken);
    }

    /// <summary>FR-513, §4.103: a rule a pipeline names can't be deleted (409 naming the pipelines).</summary>
    public Task<Result> DeleteRuleAsync(Guid projectId, string key, uint? version, CancellationToken cancellationToken) =>
        DeleteAsync(projectId, db.PackRules, PackComponentKind.Rule, key, version, cancellationToken);

    /// <summary>
    /// FR-514: runs rule <paramref name="key"/> (or the unsaved definition in the request) on sample inputs, or on one of
    /// its saved examples, with a trace of every formula. Definition problems come back as <c>diagnostics</c> and nothing
    /// runs; inputs that aren't a JSON object, or an example the rule doesn't have, are 400 <c>VALIDATION</c>. Bounded by
    /// the engine's limits (§4.117), and never throws: an unexpected failure is the result's <c>FORMULA_EVAL</c> error.
    /// </summary>
    public async Task<Result<PackRuleTestResultDto>> TestRuleAsync(Guid projectId, string key, TestPackRuleRequest request, CancellationToken cancellationToken)
    {
        var pack = await PackOfAsync(projectId, cancellationToken);
        if (pack.IsFailure)
        {
            return Result.Failure<PackRuleTestResultDto>(pack.Error!);
        }

        if (PackKeys.CheckKey(PackComponentKind.Rule, key) is { } badKey)
        {
            return Result.Failure<PackRuleTestResultDto>(badKey);
        }

        var saved = await FindRuleAsync(pack.Value.Id, key, cancellationToken);
        var definition = JsonText(request.Definition);
        if (saved is null && definition is null)
        {
            return Result.Failure<PackRuleTestResultDto>(new DomainError(ErrorCodes.NotFound, $"'{key}' was not found in this pack."));
        }

        var type = request.Type ?? saved?.Type ?? UserPackRuleType.Check;
        if (UserPackEdits.CheckStoredJson("definition", definition) is { } unstorable)
        {
            return Result.Failure<PackRuleTestResultDto>(unstorable); // FR-521: 400 VALIDATION, as a save would be
        }

        var official = runs.OfficialNames(_copyOf);
        var parsed = RuleParser.Parse(key, type, definition ?? saved!.Definition, official.OriginOf(key, type, definition ?? saved!.Definition));
        var keptFrom = official.CopyOf is { } origin && official.KeepsDataSource(key, type, definition ?? saved!.Definition) ? origin : null;
        IReadOnlyList<string>? expected = null;
        RuleExample? chosen = null;
        JsonElement inputs;
        if (request.Example is { } name)
        {
            var examples = RuleValidation.ParseExamples(saved?.Examples, []);
            if (examples.FirstOrDefault(e => e.Name == name) is not { } example)
            {
                return Invalid<PackRuleTestResultDto>("example", $"The rule has no saved example '{name}'.");
            }

            (inputs, expected, chosen) = (example.Inputs, example.Findings, example);
        }
        else if (request.Inputs is { ValueKind: not (JsonValueKind.Undefined or JsonValueKind.Null) } given)
        {
            if (given.ValueKind != JsonValueKind.Object)
            {
                return Invalid<PackRuleTestResultDto>("inputs", "The inputs are a JSON object by input name.");
            }

            inputs = given;
        }
        else
        {
            inputs = EmptyObject();
        }

        // FR-515, FR-516: a computation returns its output; a data source runs its requests (or an example's responses).
        if (parsed.Diagnostics.Count == 0 && parsed.Rule is ComputeRule compute)
        {
            return Result.Success(TestCompute(key, compute, inputs, chosen, cancellationToken));
        }

        if (parsed.Diagnostics.Count == 0 && parsed.Rule is FetchRule fetch)
        {
            return await TestFetchAsync(projectId, pack.Value.Id, key, fetch, inputs, chosen, keptFrom, cancellationToken);
        }

        // FR-618: a template rule returns its document (the Rules page's live preview sends the unsaved definition).
        if (parsed.Diagnostics.Count == 0 && parsed.Rule is RenderRule render)
        {
            return Result.Success(TestRender(key, render, inputs, chosen, cancellationToken));
        }

        if (parsed.Rule is not CheckRule rule || parsed.Diagnostics.Count > 0)
        {
            return Result.Success(new PackRuleTestResultDto([.. parsed.Diagnostics.Select(ToDto)], [], null, [], null, false, 0, expected, false));
        }

        CheckRuleResult result;
        try
        {
            result = RuleValidation.Test(rule, inputs, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // FR-521: a rule evaluation never fails the request; the tester shows the error.
            LogRuleTestFailed(logger, ex, key);
            var error = new FormulaError(FormulaErrorCodes.Eval, "The rule couldn't be evaluated.");
            result = new CheckRuleResult([$"{key}: {error.Message}"], error, 0, []);
        }

        var passed = expected is null ? result.Passed : result.Findings.SequenceEqual(expected, StringComparer.Ordinal);
        return Result.Success(new PackRuleTestResultDto(
            [], result.Findings, null, UserPackRuleTrace.Of(result.Trace), ToDto(result.Error), result.LimitHit, result.Steps, expected, passed));
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The rule tester couldn't evaluate rule {RuleKey}")]
    private static partial void LogRuleTestFailed(ILogger logger, Exception exception, string ruleKey);

    private async Task<PackRule?> FindRuleAsync(Guid packId, string key, CancellationToken cancellationToken) =>
        _following is { } followed && followed.PackId == packId
            ? FollowedRows<PackRule>(followed).FirstOrDefault(r => r.Key == key) // FR-624: an official pack's rule
            : await db.PackRules.AsNoTracking().FirstOrDefaultAsync(r => r.PackId == packId && r.Key == key, cancellationToken);

    /// <summary>FR-513: a title, a storable definition object and examples list, within the limits, with no definition
    /// problem (every one listed: 400 <c>VALIDATION</c>); a failing example is saved.</summary>
    private static DomainError? Apply(
        PackRule rule, UserPackRuleType type, string? title, JsonElement? definitionJson, JsonElement? examplesJson, OfficialPackNames official,
        CancellationToken cancellationToken)
    {
        var definition = JsonText(definitionJson);
        var examples = JsonText(examplesJson) ?? "[]";
        // FR-624: a copy's kept official data source, unchanged, keeps its official-only fields.
        var errors = UserPackRules.Check(rule.Key, title, type, definition, examples, official, cancellationToken);
        if (errors.Count > 0)
        {
            return errors.Count == 1 || errors[0].Code != ErrorCodes.Validation
                ? errors[0]
                : new DomainError(ErrorCodes.Validation, "The rule has problems; each is listed under its field.")
                {
                    Details = [.. errors.Select(e => $"{e.Field}: {e.Message}")],
                };
        }

        rule.Type = type;
        rule.Title = title!.Trim();
        rule.Definition = RuleDefinitionForm.Normalise(type, definition!); // D-1.0.0-56: let/output.value as ordered lists
        rule.Examples = examples;
        return null;
    }

    private static PackRuleDto ToDto(PackRule r, UserPackUsers users) =>
        new(
            r.Key,
            r.Type,
            r.Title,
            JsonOf(r.Definition) ?? default,
            JsonOf(r.Examples) ?? default,
            [.. UserPackRules.Diagnostics(new UserPackRule(r.Key, r.Type, r.Title, r.Definition, r.Examples)).Select(ToDto)],
            users.Of(PackComponentKind.Rule, r.Key),
            r.RowVersion);

    private static RuleDiagnosticDto ToDto(RuleDiagnostic d) => new(d.Code, d.Path, d.Message, d.Position);

    private static RuleFormulaErrorDto? ToDto(FormulaError? e) => e is null ? null : new(e.Code, e.Message, e.Position);
}
