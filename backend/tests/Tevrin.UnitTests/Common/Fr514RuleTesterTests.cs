using Tevrin.Api.Auth;
using Tevrin.Api.Features.Packs;
using Tevrin.Engine.Domain.Formulas;
using Tevrin.Engine.Domain.Rules;

namespace Tevrin.UnitTests.Common;

/// <summary>
/// FR-514, FR-520 (1.0.0 M94): the rule tester is limited per user (60 a minute by default, <c>Auth:RateLimits:RuleTestPerMinute</c>),
/// and the rule catalogue is the engine's own metadata: every check kind with its parameters, every function and macro with
/// its parameters, description and example.
/// </summary>
public sealed class Fr514RuleTesterTests
{
    [Fact]
    public void FR514_the_rule_tester_is_limited_to_60_a_minute_per_user_by_default()
    {
        Assert.Equal(60, new TevrinAuthOptions.RateLimitSettings().RuleTestPerMinute);
        Assert.Equal("pack-rule-test", AuthConstants.RuleTestRateLimit);
    }

    [Fact]
    public void FR514_the_tester_returns_at_most_16_KB_per_trace_value_and_1_MB_in_all_marking_the_rest_truncated()
    {
        var value = FormulaValue.FromText(new string('a', 15 * 1024));
        var tooLarge = new RuleTraceEntry("checks[0].value", null, "big", FormulaValue.FromText(new string('b', 17 * 1024)), null);
        RuleTraceEntry[] trace = [tooLarge, .. Enumerable.Range(0, 100).Select(i => new RuleTraceEntry("checks[1].that", $"[{i}]", "text", value, null))];

        var returned = UserPackRuleTrace.Of(trace);

        Assert.Equal(101, returned.Count);
        Assert.True(returned[0].Truncated);
        Assert.Null(returned[0].Value);
        var whole = returned.Skip(1).TakeWhile(t => !t.Truncated).ToList();
        Assert.Equal(UserPackRuleTrace.MaxTotalBytes / (15 * 1024 + 2), whole.Count);
        Assert.All(returned.Skip(1 + whole.Count), t => Assert.True(t.Truncated && t.Value is null && t.Formula == "text"));
        Assert.True(returned.Where(t => t.Value is not null).Sum(t => t.Value!.Value.GetRawText().Length) <= UserPackRuleTrace.MaxTotalBytes);
    }

    [Fact]
    public void FR520_the_catalogue_lists_every_check_kind_function_and_macro_from_the_metadata()
    {
        var catalogue = UserPackRuleEndpoints.Catalogue;

        Assert.Equal(CheckKinds.CommonKeys, catalogue.CommonCheckKeys);
        Assert.Equal(CheckKinds.All.Select(k => k.Name), catalogue.CheckKinds.Select(k => k.Name));
        Assert.Equal(FormulaCatalogue.Functions.Select(f => f.Name), catalogue.Functions.Select(f => f.Name));
        Assert.Equal(FormulaCatalogue.Macros.Select(f => f.Name), catalogue.Macros.Select(f => f.Name));
        var each = catalogue.CheckKinds.Single(k => k.Name == "each");
        Assert.Equal(["over", "as", "where", "that"], each.Parameters.Select(p => p.Name));
        Assert.Equal(["formula", "name", "formula", "formula"], each.Parameters.Select(p => p.Type));
        Assert.Equal("S1: lines[1] is a claim with no fact", each.ExampleFinding);
        var round = catalogue.Functions.Single(f => f.Name == "round");
        Assert.All(catalogue.Functions.Concat(catalogue.Macros), f =>
        {
            Assert.False(string.IsNullOrWhiteSpace(f.Description));
            Assert.False(string.IsNullOrWhiteSpace(f.Example));
            Assert.False(string.IsNullOrWhiteSpace(f.ExampleResult));
        });
        Assert.Equal(FormulaCatalogue.NumbersGroup, round.Group);
    }
}
