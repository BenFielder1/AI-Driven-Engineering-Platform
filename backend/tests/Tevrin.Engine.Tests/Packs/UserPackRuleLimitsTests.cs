using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Packs;
using static Tevrin.Engine.Tests.Packs.UserPackFixture;
using static Tevrin.Engine.Tests.Packs.UserPackRulesTests;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>
/// FR-513, FR-514 (1.0.0 M94 review): a rule's examples run on every validation, so they are capped at 256 KB in all
/// (409 <c>LIMIT_EXCEEDED</c>, <c>rule_examples</c>), the cached results cost the same whatever the rule's size (a large
/// rule can't evict the others), a cancelled validation isn't cached, and a run that only rules block says so.
/// </summary>
public sealed class UserPackRuleLimitsTests
{
    /// <summary>One example whose input text is about <paramref name="bytes"/> long.</summary>
    private static string ExamplesOf(int bytes, string name = "big") =>
        $$$"""[{"name":"{{{name}}}","inputs":{"post":{"title":"{{{new string('a', bytes)}}}"}},"findings":[]}]""";

    [Fact]
    public void FR513_4_105_examples_over_256_KB_in_all_are_LIMIT_EXCEEDED_rule_examples_on_save_and_import()
    {
        var atLimit = ExamplesOf(PackLimits.MaxRuleExamplesBytes - 100);
        var over = ExamplesOf(PackLimits.MaxRuleExamplesBytes);

        Assert.Empty(UserPackRules.Check("big", "Big", UserPackRuleType.Check, HasTitleDefinition, atLimit, TestContext.Current.CancellationToken));
        var error = Assert.Single(UserPackRules.Check("big", "Big", UserPackRuleType.Check, HasTitleDefinition, over, TestContext.Current.CancellationToken));
        Assert.Equal((EngineErrorCodes.LimitExceeded, PackLimits.Names.RuleExamples), (error.Code, error.Reason));
        var content = Content with { Rules = [new UserPackRule("big", UserPackRuleType.Check, "Big", HasTitleDefinition, over)] };
        var import = Assert.Single(PackLimits.Check(content));
        Assert.Equal(PackLimits.Names.RuleExamples, import.Reason);
    }

    [Fact]
    public void FR514_a_large_rule_costs_the_cache_what_a_small_one_does_so_it_cant_evict_the_others()
    {
        var small = new UserPackRule("small-cached", UserPackRuleType.Check, "Small", HasTitleDefinition, PassingExamples);
        var first = UserPackRules.Diagnostics(small, TestContext.Current.CancellationToken);

        // 100 rules of ~200 KB each: 20 MB of rules, more than a size-charged 16 MB cache would hold.
        for (var i = 0; i < 100; i++)
        {
            var big = new UserPackRule($"big-{i}", UserPackRuleType.Check, "Big", HasTitleDefinition, ExamplesOf(200 * 1024, $"e{i}"));
            _ = UserPackRules.Diagnostics(big, TestContext.Current.CancellationToken);
        }

        Assert.Same(first, UserPackRules.Diagnostics(small, TestContext.Current.CancellationToken));
    }

    [Fact]
    public void FR514_a_cancelled_validation_throws_and_isnt_cached()
    {
        var rule = new UserPackRule("cancelled", UserPackRuleType.Check, "Cancelled", HasTitleDefinition, FailingExamples);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => UserPackRules.Diagnostics(rule, cancelled.Token));

        var diagnostic = Assert.Single(UserPackRules.Diagnostics(rule, TestContext.Current.CancellationToken));
        Assert.Equal(RuleErrorCodes.ExampleFailed, diagnostic.Code);
    }

    [Fact]
    public void FR514_PACK_INVALID_names_the_rules_when_only_rules_block_the_run()
    {
        UserPackRuleDiagnostic[] examples =
        [
            new("has-title", RuleErrorCodes.ExampleFailed, "examples.a", "m"),
            new("has-body", RuleErrorCodes.ExampleFailed, "examples.b", "m"),
        ];
        UserPackRuleDiagnostic[] definition = [new("has-title", "FORMULA_SYNTAX", "checks[0].that", "m", 4)];
        UserPackDiagnostic[] pipeline = [new("triage", "DEF_PARSE", "$", "m")];

        Assert.Equal("Rules 'has-title', 'has-body': examples fail. Fix the rule or its examples first.", UserPackRuns.Invalid([], examples).Message);
        Assert.Equal("Rule 'has-title': the definition has problems. Fix it first.", UserPackRuns.Invalid([], definition).Message);
        Assert.Equal(UserPackRuns.Invalid(pipeline).Message, UserPackRuns.Invalid(pipeline, examples).Message);
        Assert.Equal(3, UserPackRuns.Invalid(pipeline, examples).Details.Count);
    }
}
