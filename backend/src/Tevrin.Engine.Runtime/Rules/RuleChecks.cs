using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Engine.Runtime.Rules;

/// <summary>
/// A check entry bound for a run: the name its findings are attributed to, the <see cref="IGuard"/> to evaluate, and the
/// inputs to resolve for it (a guard's declared <c>inputs:</c>, or a rule's own).
/// </summary>
public sealed record BoundCheck(string Name, IGuard Guard, DeclaredInputs? Inputs)
{
    /// <summary><paramref name="reason"/> attributed to the check (<c>&lt;name&gt;: &lt;reason&gt;</c>). A rule's formula error
    /// finding already names the rule (<c>&lt;key&gt;: FORMULA_…</c>), so it isn't prefixed again. FR-519: a rule an official
    /// pack converted from a guard is named by that guard's name (<see cref="RuleAliases.Label"/>).</summary>
    public string Attribute(string reason)
    {
        ArgumentNullException.ThrowIfNull(reason);
        return Guard is CheckRuleGuard rule
            && (reason.StartsWith(Name + ": FORMULA_", StringComparison.Ordinal) || reason.StartsWith(rule.Rule.Key + ": FORMULA_", StringComparison.Ordinal))
            ? reason
            : $"{Name}: {reason}";
    }
}

/// <summary>
/// FR-513 (1.0.0, §4.120): binds a <c>{ rule: &lt;key&gt; }</c> entry of a run's definition to the rule of the run's pack:
/// a user pack's from its pinned version's snapshot, an official pack's from the rule files it registered. Nothing in an
/// artefact chooses the rule (FR-521): the key is the definition's, the pack the run's. The rule runs where a guard would
/// (<c>requires</c>, <c>validate</c>, <c>veto</c>, <c>conversation.stop</c>, <c>aggregate.disagreement</c>) as a
/// <see cref="CheckRuleGuard"/>, which reads its declared inputs (<see cref="DeclaredInputsFact"/>) and fails with its
/// findings. A rule the pack doesn't have fails the stage with <c>DEFINITION_UNAVAILABLE</c>.
/// </summary>
public sealed class RuleChecks(PipelineDefinitionResolver definitions, PipelineRegistry registry, UserPackVersionCache? userPacks = null)
{
    /// <summary>The check rule <paramref name="key"/> of <paramref name="run"/>'s pack, bound as a guard.</summary>
    public async Task<BoundCheck> BindAsync(PipelineRun run, string key, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(key);
        var packId = (await definitions.ResolveAsync(run, cancellationToken))?.PackId;
        var rules = packId is null
            ? PackRuleSet.Empty
            : UserPackIds.IsUserPack(packId)
                ? userPacks is not null && userPacks.TryGet(packId, out var version) ? version.Rules : PackRuleSet.Empty
                : registry.RulesOf(packId);
        // FR-519: a rule an official pack converted from a guard keeps the guard's name in its findings.
        var label = packId is null || UserPackIds.IsUserPack(packId) ? RuleReferences.Label(key) : RuleAliases.Label(key, registry.AliasesOf(packId));
        return rules.Find(key) is CheckRule rule
            ? new BoundCheck(label, new CheckRuleGuard(rule, packId!), rule.Inputs)
            : throw new JobFailedException($"Rule '{key}' is not available to this run.", transient: false, EngineErrorCodes.DefinitionUnavailable);
    }

    /// <summary>
    /// A guard or rule entry bound for <paramref name="run"/>: the rule when <paramref name="rule"/> is set, else the guard
    /// <paramref name="guard"/> bound in <paramref name="services"/> with its declared <paramref name="inputs"/> (a guard
    /// that isn't bound fails the stage with <c>DEFINITION_UNAVAILABLE</c>).
    /// </summary>
    public static async Task<BoundCheck> BindAsync(
        IServiceProvider services, PipelineRun run, string? guard, string? rule, DeclaredInputs? inputs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (rule is not null)
        {
            var checks = services.GetService(typeof(RuleChecks)) as RuleChecks
                ?? throw new JobFailedException("Rules aren't available on this host.", transient: false, EngineErrorCodes.DefinitionUnavailable);
            return await checks.BindAsync(run, rule, cancellationToken);
        }

        ArgumentNullException.ThrowIfNull(guard);
        var bound = services.GetPipelineGuard(guard)
            ?? throw new JobFailedException($"Guard '{guard}' is not bound.", transient: false, EngineErrorCodes.DefinitionUnavailable);
        return new BoundCheck(guard, bound, inputs);
    }
}

/// <summary>
/// FR-512, FR-513, FR-521: a check rule as a guard. It evaluates the rule over the declared inputs the engine resolved for
/// it (none: every input is <c>null</c>), counts the evaluation (<see cref="RuleTelemetry"/>), and passes when the rule finds
/// nothing; otherwise it fails with the findings in order, a run-time formula error among them as
/// <c>&lt;rule key&gt;: &lt;error&gt;</c>. The evaluation is bounded (§4.117) and cancellable.
/// </summary>
public sealed class CheckRuleGuard(CheckRule rule, string packId) : IGuard
{
    public CheckRule Rule => rule;

    public Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var inputs = context.Facts.Get<DeclaredInputsFact>()?.Values ?? default;
        var result = CheckRuleEvaluator.Evaluate(rule, inputs, cancellationToken);
        RuleTelemetry.Record(packId, result);
        return Task.FromResult(RuleReferences.Verdict(result.Findings));
    }
}
