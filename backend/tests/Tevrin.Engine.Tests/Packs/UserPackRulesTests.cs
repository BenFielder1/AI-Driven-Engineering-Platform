using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Packs;
using static Tevrin.Engine.Tests.Packs.UserPackFixture;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>
/// FR-513, FR-514 (1.0.0 M94): rules as a user-pack component. A rule's examples run on every validation: a failing one is
/// <c>RULE_EXAMPLE_FAILED</c> naming the rule and the example, and the pack can't run or be published. Rules are in the
/// snapshot (without their examples), in the usage a delete checks, in readiness, and in the export, which imports back
/// to the same snapshot hash.
/// </summary>
public sealed class UserPackRulesTests
{
    internal const string HasTitleDefinition =
        """{"inputs":{"post":"output"},"checks":[{"id":"T1","kind":"require","that":"post.title != null","message":"the post has no title"}]}""";

    internal const string PassingExamples =
        """[{"name":"titled","inputs":{"post":{"title":"Hi"}},"findings":[]},{"name":"untitled","inputs":{"post":{}},"findings":["T1: the post has no title"]}]""";

    /// <summary>An example that expects no finding where the rule now finds one.</summary>
    internal const string FailingExamples = """[{"name":"untitled","inputs":{"post":{}},"findings":[]}]""";

    private static readonly UserPackRule HasTitle = new("has-title", UserPackRuleType.Check, "Has a title", HasTitleDefinition, PassingExamples);

    /// <summary>The fixture pack whose draft stage also validates with the rule.</summary>
    private static UserPackContent WithRule(UserPackRule rule) => Content with
    {
        Rules = [rule],
        Pipelines = [Triage with { Yaml = Edit("      - { agent: editor }\n", "      - { rule: has-title }\n      - { agent: editor }\n") }],
    };

    [Fact]
    public void FR513_a_pack_whose_rules_pass_their_examples_compiles_and_its_snapshot_holds_the_rule_without_examples()
    {
        var compiled = UserPackCompiler.Compile(WithRule(HasTitle), null, Official, TestContext.Current.CancellationToken);

        Assert.True(compiled.IsValid, string.Join("; ", compiled.Diagnostics.Concat<object>(compiled.RuleDiagnostics)));
        Assert.True(compiled.CanRun);
        using var snapshot = JsonDocument.Parse(compiled.Snapshot!.Json);
        var rule = Assert.Single(snapshot.RootElement.GetProperty("rules").EnumerateArray());
        Assert.Equal(["definition", "key", "type"], rule.EnumerateObject().Select(p => p.Name));
        var version = UserPackVersion.FromSnapshot(compiled.Snapshot);
        Assert.IsType<CheckRule>(version!.Rules.Find("has-title"));
    }

    [Fact]
    public void FR514_4_104_a_rules_examples_are_not_in_the_hash()
    {
        var withExamples = UserPackCompiler.Compile(WithRule(HasTitle), null, Official, TestContext.Current.CancellationToken);
        var without = UserPackCompiler.Compile(WithRule(HasTitle with { Examples = null }), null, Official, TestContext.Current.CancellationToken);

        Assert.Equal(withExamples.Snapshot!.ContentHash, without.Snapshot!.ContentHash);
    }

    [Fact]
    public void FR514_an_example_the_edited_rule_now_fails_is_RULE_EXAMPLE_FAILED_naming_the_rule_and_example_and_the_pack_cant_run_or_publish()
    {
        var content = WithRule(HasTitle with { Examples = FailingExamples });

        var compiled = UserPackCompiler.Compile(content, null, Official, TestContext.Current.CancellationToken);

        var diagnostic = Assert.Single(compiled.RuleDiagnostics);
        Assert.Equal((RuleErrorCodes.ExampleFailed, "has-title", "examples.untitled"), (diagnostic.Code, diagnostic.Rule, diagnostic.Path));
        Assert.Contains("'has-title'", diagnostic.Message, StringComparison.Ordinal);
        Assert.Contains("'untitled'", diagnostic.Message, StringComparison.Ordinal);
        Assert.Empty(compiled.Diagnostics);
        Assert.False(compiled.IsValid);
        Assert.False(compiled.CanRun);
        Assert.False(compiled.CanPublish(0));
        var readiness = UserPackReadiness.Of(content, [new PackSecretState("TOKEN", true, ["api.acme.test"])], Official, TestContext.Current.CancellationToken);
        Assert.Equal([new RuleReadiness("has-title", "Has a title", 1)], readiness.Rules);
        Assert.False(readiness.CanRun);
        Assert.False(readiness.CanPublish);
        var invalid = UserPackRuns.Invalid(compiled.DiagnosticsOf("triage"), compiled.RuleDiagnostics);
        Assert.Contains(invalid.Details, d => d.StartsWith("RULE_EXAMPLE_FAILED at rules.has-title:examples.untitled", StringComparison.Ordinal));
        Assert.Equal("Rule 'has-title': examples fail. Fix the rule or its examples first.", invalid.Message);
    }

    [Fact]
    public void FR513_a_pipeline_naming_a_rule_uses_it_and_an_unnamed_rule_is_unused()
    {
        var spare = HasTitle with { Key = "spare", Examples = null };
        var content = WithRule(HasTitle) with { Rules = [HasTitle, spare] };

        var users = UserPackUsage.UsersOf(content);
        var readiness = UserPackReadiness.Of(content, [], Official, TestContext.Current.CancellationToken);

        Assert.Equal(["triage"], users.Of(PackComponentKind.Rule, "has-title"));
        Assert.Empty(users.Of(PackComponentKind.Rule, "spare"));
        Assert.Contains(new PackComponentRef(PackComponentKind.Rule, "spare"), readiness.UnusedComponents);
        Assert.DoesNotContain(new PackComponentRef(PackComponentKind.Rule, "has-title"), readiness.UnusedComponents);
    }

    [Fact]
    public void FR513_a_save_refuses_definition_problems_with_their_code_and_position_but_keeps_a_failing_example()
    {
        var syntax = UserPackRules.Check("has-title", "Has a title", UserPackRuleType.Check, HasTitleDefinition.Replace("post.title != null", "post.title !=", StringComparison.Ordinal), null, TestContext.Current.CancellationToken);
        var unknown = UserPackRules.Check("has-title", "Has a title", UserPackRuleType.Check, HasTitleDefinition.Replace("post.title != null", "eval(post.title)", StringComparison.Ordinal), null, TestContext.Current.CancellationToken);
        var failingExample = UserPackRules.Check("has-title", "Has a title", UserPackRuleType.Check, HasTitleDefinition, FailingExamples, TestContext.Current.CancellationToken);

        var syntaxError = Assert.Single(syntax);
        Assert.Equal((EngineErrorCodes.Validation, "definition.checks[0].that"), (syntaxError.Code, syntaxError.Field));
        Assert.StartsWith("FORMULA_SYNTAX (at ", syntaxError.Message, StringComparison.Ordinal);
        var unknownError = Assert.Single(unknown);
        Assert.Equal("definition.checks[0].that", unknownError.Field);
        Assert.StartsWith("FORMULA_UNKNOWN_NAME (at 0): ", unknownError.Message, StringComparison.Ordinal);
        Assert.Empty(failingExample);
    }

    [Fact]
    public void FR513_4_103_a_rule_over_20_checks_or_20_examples_is_LIMIT_EXCEEDED_and_bad_json_VALIDATION()
    {
        var check = """{"kind":"require","that":"true","message":"x"}""";
        var checks = $$"""{"checks":[{{string.Join(",", Enumerable.Repeat(check, 21))}}]}""";
        var examples = "[" + string.Join(",", Enumerable.Range(0, 21).Select(i => $$"""{"name":"e{{i}}","inputs":{},"findings":[]}""")) + "]";

        var tooManyChecks = Assert.Single(UserPackRules.Check("many", "Many", UserPackRuleType.Check, checks, null, TestContext.Current.CancellationToken));
        var tooManyExamples = Assert.Single(UserPackRules.Check("many", "Many", UserPackRuleType.Check, HasTitleDefinition, examples, TestContext.Current.CancellationToken));
        var notAnObject = Assert.Single(UserPackRules.Check("many", "Many", UserPackRuleType.Check, "[]", null, TestContext.Current.CancellationToken));
        var exponent = Assert.Single(UserPackRules.Check("many", "Many", UserPackRuleType.Check, """{"checks":[{"kind":"length","value":"x","unit":"characters","max":1e3,"message":"m"}]}""", null, TestContext.Current.CancellationToken));

        Assert.Equal((EngineErrorCodes.LimitExceeded, PackLimits.Names.RuleChecks), (tooManyChecks.Code, tooManyChecks.Reason));
        Assert.Equal((EngineErrorCodes.LimitExceeded, PackLimits.Names.RuleExamples), (tooManyExamples.Code, tooManyExamples.Reason));
        Assert.Equal((EngineErrorCodes.Validation, "definition"), (notAnObject.Code, notAnObject.Field));
        Assert.Equal((EngineErrorCodes.Validation, "definition"), (exponent.Code, exponent.Field));
    }

    [Fact]
    public void FR462_FR513_an_exported_rule_imports_back_with_its_examples_and_the_same_snapshot_hash()
    {
        var content = WithRule(HasTitle) with { Tools = [], Agents = [Writer with { Tools = [] }, Editor], SecretNames = [] };
        content = content with { Pipelines = [Triage with { Yaml = Edit("agent: { key: writer, prompt: writer, tools: [lookup] }", "agent: { key: writer, prompt: writer }", content.Pipelines[0].Yaml!) }] };
        var original = UserPackCompiler.Compile(content, null, Official, TestContext.Current.CancellationToken);
        Assert.True(original.IsValid, string.Join("; ", original.Diagnostics.Concat<object>(original.RuleDiagnostics)));

        var zip = PackExport.Write("Triage pack", content);
        var plan = PackImportPlanner.Plan(UserPackContent.Empty, PackImportReader.Read(PackArchive.ReadZip("pack.zip", zip)), TestContext.Current.CancellationToken);

        Assert.Empty(plan.Problems);
        Assert.Contains(new PackComponentRef(PackComponentKind.Rule, "has-title"), plan.Added);
        var rule = Assert.Single(plan.Merged.Rules);
        Assert.Equal((HasTitle.Key, HasTitle.Type, HasTitle.Title), (rule.Key, rule.Type, rule.Title));
        Assert.True(JsonElement.DeepEquals(Json(HasTitle.Definition), Json(rule.Definition)));
        Assert.True(JsonElement.DeepEquals(Json(HasTitle.Examples!), Json(rule.Examples!)));
        var imported = UserPackCompiler.Compile(plan.Merged, null, Official, TestContext.Current.CancellationToken);
        Assert.Equal(original.Snapshot!.ContentHash, imported.Snapshot!.ContentHash);
        Assert.Equal(zip, PackExport.Write("Triage pack", plan.Merged));
    }

    [Fact]
    public void FR462_FR513_the_rule_file_lays_out_keys_in_a_fixed_order_whatever_the_stored_order()
    {
        var reordered = """{"checks":[{"message":"the post has no title","that":"post.title != null","kind":"require","id":"T1"}],"inputs":{"post":"output"}}""";

        var file = RuleFiles.Write(HasTitle);

        Assert.Equal(file, RuleFiles.Write(HasTitle with { Definition = reordered }));
        Assert.Equal(
            """
            key: "has-title"
            type: check
            title: "Has a title"
            inputs:
              post: "output"
            checks:
              - id: "T1"
                kind: "require"
                that: "post.title != null"
                message: "the post has no title"
            examples:
              - name: "titled"
                inputs:
                  post:
                    title: "Hi"
                findings: []
              - name: "untitled"
                inputs:
                  post: {}
                findings: ["T1: the post has no title"]

            """.ReplaceLineEndings("\n"),
            file);
        Assert.Contains(("rules/has-title.rule.yaml", file), PackExport.Files("Pack", WithRule(HasTitle)));
    }

    [Fact]
    public void FR462_FR513_a_rule_file_with_a_wrong_key_or_an_unknown_function_is_an_import_problem_and_a_failing_example_isnt()
    {
        static IReadOnlyList<PackImportProblem> Problems(string text) =>
            PackImportPlanner.Plan(UserPackContent.Empty, PackImportReader.Read(PackArchive.Read([new PackUpload("has-title.rule.yaml", System.Text.Encoding.UTF8.GetBytes(text))]))).Problems;
        var good = RuleFiles.Write(HasTitle);

        var wrongKey = Problems(good.Replace("key: \"has-title\"", "key: \"other\"", StringComparison.Ordinal));
        var unknown = Problems(good.Replace("post.title != null", "eval(post.title)", StringComparison.Ordinal));
        var failing = Problems(RuleFiles.Write(HasTitle with { Examples = FailingExamples }));

        Assert.Contains(wrongKey, p => p.Path == "has-title.rule.yaml" && p.Message.StartsWith("key: ", StringComparison.Ordinal));
        Assert.Contains(unknown, p => p.Message.Contains("FORMULA_UNKNOWN_NAME", StringComparison.Ordinal) && p.Message.StartsWith("definition.checks[0].that: ", StringComparison.Ordinal));
        Assert.Empty(failing);
    }

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
