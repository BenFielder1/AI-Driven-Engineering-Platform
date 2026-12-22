using Tevrin.Domain.Common;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Infrastructure.Agents;

namespace Tevrin.UnitTests.Execution;

/// <summary>FR-635: the plan fields for small steps, their rules, and older plans staying as they were.</summary>
public class PlanStepFieldsTests
{
    private const string Specification = """
        # Shop

        ## Functional Requirements

        - FR-1: Orders are listed.
        - FR-2: An order can be opened.

        ## API

        GET /api/orders
        """;

    private static readonly PlanReferences References = new(
        SpecificationIndex.Parse(Specification),
        new HashSet<string>(StringComparer.Ordinal) { "README.md", "src/App.tsx" });

    private static readonly PlanAgents Checked = PlanAgents.None with { References = References };

    private static DeclaredFile Create(string path) => new(path, FileAction.Create);

    private static DeclaredFile Modify(string path) => new(path, FileAction.Modify);

    private static PlanStep Step(int number, int[] dependencies, params DeclaredFile[] files) =>
        new(number, $"Step {number}", $"Do {number}", files, dependencies, Covers: ["FR-1"]) { Shared = [] };

    private static IReadOnlyList<string> Reasons(PlanAgents agents, params PlanStep[] plan)
    {
        var result = PlanValidator.Validate(plan, agents: agents);
        if (result.IsSuccess)
        {
            return [];
        }

        Assert.Equal(ErrorCodes.InvalidPlan, result.Error!.Code);
        return result.Error.Details;
    }

    [Fact]
    public void FR635_A_plan_that_follows_every_rule_is_valid_and_normalised()
    {
        var result = PlanValidator.Validate(
            [
                Step(1, [], Create("src/orders.ts")) with { Sections = [" API ", "api"], Read = ["./README.md", "README.md"], Shared = [" lockfile "] },
                Step(2, [1], Modify("src/App.tsx")) with { Read = ["src/orders.ts"] },
            ],
            agents: Checked);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(["API"], result.Value[0].Sections);
        Assert.Equal(["README.md"], result.Value[0].Read);
        Assert.Equal(["lockfile"], result.Value[0].Shared);
        Assert.Null(result.Value[1].Sections);
    }

    [Fact]
    public void FR635_A_section_must_be_a_heading_of_the_specification()
    {
        var reasons = Reasons(Checked, Step(1, [], Create("a.ts")) with { Sections = ["API", "Pages"] });

        Assert.Equal("Step 1 names the section 'Pages', which is not a heading of the specification; copy a heading exactly, or leave it out.", Assert.Single(reasons));
    }

    [Fact]
    public void FR635_A_read_file_must_exist_or_be_created_by_a_step_it_depends_on()
    {
        var reasons = Reasons(
            Checked,
            Step(1, [], Create("a.ts")),
            Step(2, [1], Create("b.ts")),
            Step(3, [2], Create("c.ts")) with { Read = ["a.ts", "b.ts", "README.md"] },
            Step(4, [1], Create("d.ts")) with { Read = ["b.ts"] },
            Step(5, [], Create("e.ts")) with { Read = ["missing.ts", "e.ts"] });

        Assert.Equal(
            [
                "Step 4 reads 'b.ts', created by step 2, but doesn't depend on step 2.",
                "Step 5 reads 'missing.ts', which is not in the repository and no earlier step creates it.",
                "Step 5 reads 'e.ts', which it creates itself; list only files that exist before the step.",
            ],
            reasons);
    }

    [Fact]
    public void FR635_Covers_must_be_set_except_on_a_step_Tevrin_added()
    {
        var reasons = Reasons(
            Checked,
            Step(1, [], Create("a.ts")) with { Covers = [] },
            Step(2, [], Create("vercel.json")) with { Covers = [], AddedBy = PlanStep.AddedByTevrin });

        Assert.Equal("Step 1 has no \"covers\"; name the requirements (FR-n) it implements.", Assert.Single(reasons));
    }

    [Fact]
    public void FR635_Covers_may_be_empty_when_the_specification_has_no_requirement_ids()
    {
        var agents = PlanAgents.None with { References = References with { Specification = SpecificationIndex.Parse("# Notes\n\nA small page.") } };

        Assert.Empty(Reasons(agents, Step(1, [], Create("a.ts")) with { Covers = [] }));
    }

    [Fact]
    public void FR635_Two_steps_changing_one_file_must_depend_on_each_other()
    {
        var reasons = Reasons(
            Checked,
            Step(1, [], Create("a.ts")),
            Step(2, [1], Create("b.ts")),
            Step(3, [1], Modify("src/App.tsx")),
            Step(4, [1], Modify("src/App.tsx")));

        Assert.Equal("Steps 3 and 4 both change 'src/App.tsx'; make step 4 depend on step 3.", Assert.Single(reasons));
    }

    [Fact]
    public void FR635_A_dependency_through_another_step_is_enough_for_a_common_file() =>
        Assert.Empty(Reasons(
            Checked,
            Step(1, [], Modify("src/App.tsx")),
            Step(2, [1], Create("b.ts")),
            Step(3, [2], Modify("src/App.tsx"))));

    [Fact]
    public void FR635_A_file_created_and_modified_without_a_dependency_is_reported_once() =>
        Assert.Single(Reasons(Checked, Step(1, [], Create("a.ts")), Step(2, [], Modify("a.ts"))));

    [Theory]
    [InlineData("../secret")]
    [InlineData("/etc/passwd")]
    [InlineData(".git/config")]
    [InlineData("C:/x.ts")]
    [InlineData("a\nb.ts")]
    public void FR635_An_unsafe_read_path_is_refused_even_in_a_stored_plan(string path)
    {
        var plan = Step(1, [], Create("a.ts")) with { Read = [path] };

        Assert.Contains("reads an invalid path", Assert.Single(Reasons(PlanAgents.None, plan)), StringComparison.Ordinal);
    }

    private static readonly PlanStep[] Older =
    [
        Step(1, [], Modify("src/App.tsx")) with { Covers = [], Shared = null },
        Step(2, [], Modify("src/App.tsx")) with { Covers = [], Shared = null },
    ];

    [Fact]
    public void FR635_An_Owners_edit_of_an_older_plan_without_the_fields_stays_valid()
    {
        Assert.False(PlanStepFields.AreUsed(Older));
        Assert.Empty(Reasons(PlanAgents.None with { References = References with { EditedByOwner = true } }, Older));
    }

    [Fact]
    public void FR635_An_edit_that_removes_the_fields_does_not_switch_the_rules_off()
    {
        var reasons = Reasons(PlanAgents.None with { References = References with { EditedByOwner = true, EarlierPlanUsedFields = true } }, Older);

        Assert.Equal(3, reasons.Count);
        Assert.Equal(2, reasons.Count(r => r.Contains("has no \"covers\"", StringComparison.Ordinal)));
        Assert.Contains("Steps 1 and 2 both change 'src/App.tsx'; make step 2 depend on step 1.", reasons);
    }

    [Fact]
    public void FR635_A_generated_plan_without_the_fields_still_follows_the_same_file_rule() =>
        Assert.Equal("Steps 1 and 2 both change 'src/App.tsx'; make step 2 depend on step 1.", Assert.Single(Reasons(Checked, Older)));

    [Fact]
    public void FR635_A_plan_without_the_fields_has_a_warning_that_it_runs_one_step_at_a_time()
    {
        Assert.Equal(PlanStepFields.OneAtATimeCode, PlanStepFields.OneAtATimeWarning(Older)!.Code);
        Assert.Null(PlanStepFields.OneAtATimeWarning([Older[0], Older[1] with { Read = [] }]));
        Assert.Null(PlanStepFields.OneAtATimeWarning([]));
    }

    /// <summary>
    /// The characterisation snapshots record this plan. Its skeleton and documentation steps cover nothing, and in an iteration
    /// its model step too, so <c>covers</c> can't be required of a generated plan without the fields.
    /// </summary>
    [Theory]
    [InlineData("", new[] { 1, 4 })]
    [InlineData("<technical_specification>\n## Functional Requirements\n\n- FR-1 [unchanged]: List.\n- FR-5 [new]: Export.\n</technical_specification>", new[] { 1, 2, 4 })]
    public void FR635_The_Fake_planners_plan_is_accepted_and_stored_unchanged(string specification, int[] withoutCovers)
    {
        var reply = new FakePlanGeneratorResponder().Respond(new LlmRequest
        {
            Model = "fake-1",
            System = "s",
            Messages = [new LlmMessage(LlmRole.User, "<project_request>\n# Demo: Todo API\n</project_request>\n" + specification)],
            MaxTokens = 100,
            Agent = SdlcAgents.PlanGenerator,
        });
        var generated = PlanAgents.None with { References = new PlanReferences(SpecificationIndex.Parse(Specification), new HashSet<string>()) };

        var before = PlanDocument.ParseAgentOutput(reply, 10, PlanAgents.None).Value;
        var after = PlanDocument.ParseAgentOutput(reply, 10, generated);

        Assert.True(after.IsSuccess, after.Error?.Message);
        Assert.Equal(
            PlanDocument.RenderChecked(SdlcArtifacts.ImplementationPlan, before, 10, PlanAgents.None).Value,
            PlanDocument.RenderChecked(SdlcArtifacts.ImplementationPlan, after.Value, 10, generated).Value);
        Assert.Equal(withoutCovers, after.Value.Where(s => s.Covers.Count == 0).Select(s => s.Number));
        Assert.NotNull(PlanStepFields.OneAtATimeWarning(after.Value));
    }

    [Fact]
    public void FR635_A_read_file_gets_the_spelling_of_the_file_it_names()
    {
        var result = PlanValidator.Validate(
            [
                Step(1, [], Create("src/Orders.ts")),
                Step(2, [1], Create("b.ts")) with { Read = ["readme.MD", "README.md", "src/orders.ts"] },
            ],
            agents: Checked);

        Assert.True(result.IsSuccess, result.Error?.Message);
        Assert.Equal(["README.md", "src/Orders.ts"], result.Value[1].Read);
    }

    [Fact]
    public void FR635_A_read_file_that_fits_two_files_is_refused_unless_it_names_one_exactly()
    {
        var agents = PlanAgents.None with
        {
            References = References with { RepoFiles = new HashSet<string>(StringComparer.Ordinal) { "Docs/a.md", "docs/a.md" } },
        };
        var step = Step(1, [], Create("a.ts"));

        Assert.Equal(
            "Step 1 reads 'DOCS/a.md', which could be 'Docs/a.md' or 'docs/a.md'; use the exact name.",
            Assert.Single(Reasons(agents, step with { Read = ["DOCS/a.md"] })));
        Assert.Empty(Reasons(agents, step with { Read = ["docs/a.md"] }));
    }

    [Fact]
    public void FR635_One_step_with_a_field_puts_the_whole_plan_under_the_rules() =>
        Assert.Single(Reasons(
            Checked,
            Step(1, [], Modify("src/App.tsx")),
            Step(2, [], Modify("src/App.tsx")) with { Shared = null }));

    [Fact]
    public void FR635_A_stored_plan_is_not_judged_again() =>
        Assert.Empty(Reasons(PlanAgents.None, Step(1, [], Create("a.ts")) with { Covers = [], Sections = ["Gone"], Read = ["gone.ts"] }));

    [Fact]
    public void FR635_Unknown_repository_files_are_not_reported_as_missing()
    {
        var agents = PlanAgents.None with { References = References with { RepoFiles = null } };

        Assert.Empty(Reasons(agents, Step(1, [], Create("a.ts")) with { Read = ["unknown.ts"] }));
    }

    [Fact]
    public void FR635_The_fields_are_written_when_set_and_read_back()
    {
        PlanStep[] plan = [Step(1, [], Create("a.ts")) with { Sections = ["API"], Read = ["README.md"], Shared = [] }];

        var markdown = PlanDocument.RenderChecked(SdlcArtifacts.ImplementationPlan, plan, null, Checked);
        Assert.True(markdown.IsSuccess, markdown.Error?.Message);
        var step = Assert.Single(PlanDocument.ParseMarkdown(markdown.Value, null).Value);

        Assert.Equal(["API"], step.Sections);
        Assert.Equal(["README.md"], step.Read);
        Assert.NotNull(step.Shared);
        Assert.Empty(step.Shared);
        Assert.Contains("**Sections:** API", markdown.Value, StringComparison.Ordinal);
        Assert.Contains("**Reads:** README.md", markdown.Value, StringComparison.Ordinal);
        Assert.DoesNotContain("**Shares:**", markdown.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void FR635_An_older_plan_is_written_exactly_as_before()
    {
        PlanStep[] plan = [new(1, "Add a", "Write a", [Create("a.ts")], [], Covers: ["FR-1"])];

        const string json = """
            {
              "format": 1,
              "steps": [
                {
                  "number": 1,
                  "title": "Add a",
                  "task": "Write a",
                  "files": [
                    {
                      "path": "a.ts",
                      "action": "create"
                    }
                  ],
                  "dependencies": [],
                  "userInstructions": null,
                  "covers": [
                    "FR-1"
                  ]
                }
              ]
            }
            """;
        Assert.Equal(json.ReplaceLineEndings("\n"), PlanDocument.ToJson(plan));
        var markdown = PlanDocument.Render(SdlcArtifacts.ImplementationPlan, plan);
        Assert.Contains("**Depends on:** none\n\n**Covers:** FR-1\n\n## Plan data", markdown, StringComparison.Ordinal);
        Assert.Equal(markdown, PlanDocument.Render(SdlcArtifacts.ImplementationPlan, PlanDocument.ReadSteps(markdown)));
    }

    [Theory]
    [InlineData("\"sections\": \"API\"", "sections")]
    [InlineData("\"read\": [1]", "read")]
    [InlineData("\"shared\": {}", "shared")]
    public void FR635_A_field_that_is_not_a_list_of_strings_is_refused(string field, string name)
    {
        var result = PlanDocument.ParseJson($$"""{"steps": [{"number": 1, "title": "t", "task": "t", {{field}}}]}""");

        Assert.Equal($"Step 1: \"{name}\" must be an array of strings.", Assert.Single(result.Error!.Details));
    }

    [Fact]
    public void FR635_Renumbering_keeps_the_fields()
    {
        var step = Step(1, [], Create("a.ts")) with { Sections = ["API"], Read = ["README.md"], Shared = ["lockfile"] };

        var moved = Assert.Single(BuildFixPlanning.Renumber([step], 4));

        Assert.Equal(5, moved.Number);
        Assert.Equal((step.Sections, step.Read, step.Shared), (moved.Sections, moved.Read, moved.Shared));
    }
}
