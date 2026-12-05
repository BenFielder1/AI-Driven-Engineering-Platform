using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Runtime.Agents;
using Tevrin.Engine.Tests.Agents;

namespace Tevrin.Engine.Tests.Rules;

/// <summary>
/// FR-513, FR-377 (1.0.0 M94): a <c>validate: [{ rule: … }]</c> entry runs where a guard would, before the validator
/// agents. Here the <c>fixture-review</c> check stage's <c>fixture.report-consistent</c> guard becomes the rule
/// <c>report-consistent</c> (registered by the fixture pack) with a <c>verifier</c> validator agent after it: when the rule
/// finds something on attempt 1, no validator agent runs for that attempt, and its findings are the retry feedback.
/// </summary>
public sealed class ValidateRuleTests
{
    private const string Volume = "weekly volume +25% > 10%";
    private const string Verifier = "verifier";
    private const string Inconsistent = $$"""{"consistent":false,"findings":["{{Volume}}"]}""";
    private const string Pass = """{ "verdict": "pass", "findings": [] }""";

    private const string ConsistentRule = """
        key: report-consistent
        type: check
        inputs:
          report: output
        checks:
          - kind: each
            when: report.consistent == false
            over: report.findings
            as: f
            that: "false"
            message: "{f}"
        """;

    private static readonly Dictionary<string, string> Rules = new(StringComparer.Ordinal) { ["report-consistent.rule.yaml"] = ConsistentRule };

    private static string WithRuleAndVerifier(string yaml)
    {
        const string Validate = "    validate:\n      - { guard: fixture.report-consistent }\n";
        Assert.Contains(Validate, yaml, StringComparison.Ordinal);
        return yaml.Replace(
            Validate,
            $"    agents:\n      - {{ key: {Verifier}, job_type: stage.run, prompt: fixture.check }}\n    validate:\n      - {{ rule: report-consistent }}\n      - {{ agent: {Verifier} }}\n",
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR513_validate_rule_findings_on_attempt_1_are_the_feedback_and_no_validator_agent_runs()
    {
        var checker = new ScriptedResponder("checker", Inconsistent, AgentStageHarness.ValidReport);
        var verifier = new ScriptedResponder(Verifier, Pass);
        using var harness = new AgentStageHarness([checker, verifier], WithRuleAndVerifier, rules: Rules);

        var result = await harness.RunStageAsync("check");

        Assert.Equal(AgentStageEnd.Stored, result.End);
        Assert.Equal(2, result.Attempts.Count);
        var (first, second) = (result.Attempts[0].AgentRun, result.Attempts[1].AgentRun);
        Assert.Equal(Volume, second.UserFeedback);
        Assert.Null(first.ValidatorFindings);
        Assert.DoesNotContain(harness.Store.AgentRuns, r => r.Id == AgentRunRules.RunId(first.Id, ValidatorAgentRules.RunKey(Verifier)));
        Assert.Single(verifier.Prompts);
    }

    [Fact]
    public async Task FR513_a_validate_rule_finding_on_every_attempt_escalates_with_its_findings()
    {
        var checker = new ScriptedResponder("checker", Inconsistent);
        var verifier = new ScriptedResponder(Verifier, Pass);
        using var harness = new AgentStageHarness([checker, verifier], WithRuleAndVerifier, rules: Rules);

        var result = await harness.RunStageAsync("check");

        Assert.Equal(AgentStageEnd.Escalated, result.End);
        Assert.Equal(Volume, result.Findings);
        Assert.Empty(verifier.Prompts);
        Assert.DoesNotContain(harness.Store.AgentRuns, r => r.Agent == Verifier);
    }
}
