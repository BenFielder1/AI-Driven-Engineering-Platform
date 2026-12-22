using Tevrin.Domain.Execution;
using Tevrin.Domain.Stack;

namespace Tevrin.UnitTests.Execution;

/// <summary>FR-628, FR-629, §4.135: step packs and the two lookups.</summary>
public class StepPackTests
{
    private static readonly string Requirements = string.Join('\n', Enumerable.Range(1, 12)
        .Select(n => $"### FR-{n} Feature {n}\nBody of feature {n}.\n- Given case {n}, when used, then it works.\n"));

    private static readonly string Spec =
        $"## 1. Overview\nOverview text.\n## 2. Functional Requirements\n{Requirements}\n## 4. Data Models\nInvoice table.\n"
        + "## 5. API Contracts\nPOST /api/invoices.\n## 7. Design System & UI/UX\nInvoice page.\n## Data Sources & Consumed APIs\nExternal feed.\n"
        + "## 9. Testing Strategy\n### API tests\nTest text.";

    private static readonly StepPackStep[] Plan =
    [
        new(1, "Scaffold", StepStatus.Completed, [], "Task one text.", [new("a.txt", FileAction.Create)]) { Notes = "Notes one.", Manifest = [new("a.txt", FileAction.Create, "h")] },
        new(2, "Invoice table", StepStatus.Completed, [1], "Task two text.", [new("db.cs", FileAction.Create)])
        {
            AgentKey = StackAgents.DataEngineer, Covers = ["FR-2"], Notes = "Added the table.", Manifest = [new("./db.cs", FileAction.Create, "h")],
        },
        new(3, "Invoice page", StepStatus.Pending, [2], "Task three text.", [new("page.tsx", FileAction.Create)]) { AgentKey = StackAgents.FrontendEngineer, Covers = ["FR-4"] },
        new(4, "Invoice endpoint", StepStatus.InProgress, [2], "Task four text.", [new("api.cs", FileAction.Modify)])
        {
            AgentKey = StackAgents.BackendEngineer, Covers = ["FR-3"], Reads = ["db.cs"], Shared = ["migrations"], UserInstructions = "Use 201.",
        },
    ];

    private static StepPackInput Input(int number = 4, string? spec = null) => new()
    {
        ProjectBrief = "An invoicing app.",
        ProjectRules = "- Be tidy.",
        Specification = SpecificationIndex.Parse(spec ?? Spec),
        Steps = Plan,
        StepNumber = number,
    };

    private static StepPack BuildWith(Func<StepPackStep, StepPackStep> change, string? spec = null) =>
        StepPack.Build(Input(spec: spec) with { Steps = [.. Plan.Select(s => s.Number == 4 ? change(s) : s)] });

    private static WorkingFileContent Present(string path, string content) => new(path, WorkingFileState.Present, content);

    // ---------- §4.135's example ----------

    [Fact]
    public void FR628_Step_4_gets_FR3_in_full_the_API_section_step_2s_work_and_only_titles_of_the_rest()
    {
        var pack = StepPack.Build(Input());
        var all = string.Join('\n', pack.Project.SpecificationIndex, pack.Project.PlanOutline, pack.Step.ToString());

        Assert.Equal("### FR-3 Feature 3\nBody of feature 3.\n- Given case 3, when used, then it works.", pack.Step.CoveredRequirements);
        Assert.Equal("## 5. API Contracts\nPOST /api/invoices.", pack.Step.Sections);
        Assert.Equal("Step 2: Invoice table\nFiles changed:\n- db.cs (create)\nNotes: Added the table.", pack.Step.EarlierWork);
        Assert.Null(pack.Step.WholeSpecification);
        Assert.All(Enumerable.Range(1, 12), n => Assert.Contains($"- FR-{n}: Feature {n}\n", pack.Project.SpecificationIndex!, StringComparison.Ordinal));
        Assert.All(Enumerable.Range(1, 12).Where(n => n != 3), n => Assert.DoesNotContain($"Body of feature {n}.", all, StringComparison.Ordinal));
        Assert.All<string>(["one", "two", "three"], n => Assert.DoesNotContain($"Task {n} text", all, StringComparison.Ordinal));
    }

    [Fact]
    public void FR628_The_plan_outline_has_one_line_per_step() =>
        Assert.Equal(
            "1. Scaffold [completed], depends on: none\n2. Invoice table [completed], depends on: step 1\n"
            + "3. Invoice page [pending], depends on: step 2\n4. Invoice endpoint [in_progress], depends on: step 2",
            StepPack.Build(Input()).Project.PlanOutline);

    [Fact]
    public void FR628_This_step_is_its_whole_entry() =>
        Assert.Equal(
            "Step 4: Invoice endpoint\nAgent: backend-engineer\nDepends on: step 2\nCovers: FR-3\n\nTask:\nTask four text.\n\n"
            + "Files to change:\n- api.cs (modify)\n\nFiles to read:\n- db.cs\n\nShared resources:\n- migrations\n\nUser instructions:\nUse 201.",
            StepPack.Build(Input()).Step.ThisStep);

    [Fact]
    public void FR628_The_project_part_is_identical_for_every_step_of_a_plan()
    {
        var packs = Plan.Select(s => StepPack.Build(Input(s.Number) with
        {
            CodebaseSummary = "Existing code.",
            Feedback = $"Feedback {s.Number}",
            HandOff = $"Hand-off {s.Number}",
            FilesToChange = [Present($"f{s.Number}", "x")],
        })).ToList();

        Assert.Single(packs.Select(p => p.Project).Distinct());
        Assert.Equal(Plan.Length, packs.Select(p => p.Step).Distinct().Count());
    }

    [Fact]
    public void FR628_A_step_that_is_not_in_the_plan_is_refused() =>
        Assert.Throws<ArgumentException>(() => StepPack.Build(Input(9)));

    // ---------- which specification text ----------

    [Theory]
    [InlineData(StackAgents.DataEngineer, "Data Models")]
    [InlineData(StackAgents.BackendEngineer, "API Contracts")]
    [InlineData(StackAgents.FrontendEngineer, "Design System & UI/UX")]
    [InlineData(StackAgents.TestEngineer, null)]
    [InlineData(PlanAgents.Generalist, null)]
    [InlineData(null, null)]
    public void FR628_Without_sections_the_layer_decides(string? agent, string? expected)
    {
        var sections = StepPack.DefaultSections(SpecificationIndex.Parse(Spec), agent);

        Assert.Equal(expected is null ? 0 : 1, sections.Count);
        Assert.All(sections, s => Assert.EndsWith(expected!, s.Title, StringComparison.Ordinal));
    }

    [Fact]
    public void FR628_A_stacks_own_sections_count_as_the_layers_default()
    {
        var index = SpecificationIndex.Parse("## 5. API Contracts\nA\n## API Contract & Error Codes\nB\n## Data Protection\nC");

        Assert.Equal(2, StepPack.DefaultSections(index, StackAgents.BackendEngineer).Count);
        Assert.Empty(StepPack.DefaultSections(index, StackAgents.DataEngineer));
    }

    [Fact]
    public void FR628_Named_sections_replace_the_default_and_a_nested_one_is_not_repeated()
    {
        var step = BuildWith(s => s with { Sections = ["API tests", "Testing Strategy", "Nowhere"] }).Step;

        Assert.Equal("## 9. Testing Strategy\n### API tests\nTest text.\n\n\"Nowhere\": no such heading in the specification.", step.Sections);
    }

    [Fact]
    public void FR628_Sections_alone_are_enough_to_leave_out_the_whole_specification()
    {
        var step = BuildWith(s => s with { Covers = [], Sections = ["Overview"] }).Step;

        Assert.Null(step.WholeSpecification);
        Assert.Null(step.CoveredRequirements);
        Assert.Equal("## 1. Overview\nOverview text.", step.Sections);
    }

    [Fact]
    public void FR628_Without_covers_and_sections_the_step_gets_the_whole_specification()
    {
        var step = BuildWith(s => s with { Covers = [] }).Step;

        Assert.Equal(Spec, step.WholeSpecification);
        Assert.Null(step.CoveredRequirements);
        Assert.Null(step.Sections);
    }

    [Fact]
    public void FR628_When_nothing_named_exists_the_step_gets_the_whole_specification() =>
        Assert.Equal(Spec, BuildWith(s => s with { Covers = ["FR-99"], Sections = ["Nowhere"] }).Step.WholeSpecification);

    [Fact]
    public void FR628_An_unknown_covered_id_is_named_and_a_repeated_one_is_given_once()
    {
        var covered = BuildWith(s => s with { Covers = ["FR-3", "fr-03", "FR-99"] }).Step.CoveredRequirements!;

        Assert.EndsWith("then it works.\n\nFR-99: not in the specification.", covered, StringComparison.Ordinal);
        Assert.Equal(2, covered.Split("FR-3 Feature").Length);
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public void FR628_Over_60000_characters_the_sections_are_listed_and_the_requirements_stay(int extra, bool listed)
    {
        const string requirement = "### FR-3 Big\n";
        const string section = "## API\ntext";
        var body = new string('x', StepPack.MaxCoveredLength - requirement.Length - section.Length + extra);

        var step = BuildWith(s => s, $"## Functional Requirements\n{requirement}{body}\n{section}").Step;

        Assert.Equal(requirement + body, step.CoveredRequirements);
        Assert.Equal(listed ? "Too long to include. Read what you need with read_spec_section:\n- API" : section, step.Sections);
    }

    // ---------- brief, summary, files, feedback, hand-off ----------

    [Fact]
    public void FR628_The_brief_is_at_most_2000_characters()
    {
        Assert.Equal("An invoicing app.", StepPack.Build(Input()).Project.Brief);
        Assert.Equal(new string('b', 2_000), StepPack.Build(Input() with { ProjectBrief = new string('b', 2_000) }).Project.Brief);
        Assert.Equal(new string('b', 1_999) + "…", StepPack.Build(Input() with { ProjectBrief = new string('b', 2_001) }).Project.Brief);
        var emoji = StepPack.Build(Input() with { ProjectBrief = string.Concat(Enumerable.Repeat("\U0001F600", 1_001)) }).Project.Brief!;
        Assert.Equal(1_999, emoji.Length);
        Assert.False(char.IsHighSurrogate(emoji[^2]));
    }

    [Fact]
    public void FR628_Parts_with_nothing_to_say_are_null()
    {
        var pack = StepPack.Build(Input(1) with { ProjectBrief = " ", ProjectRules = null });

        Assert.Equal(new StepPackProjectPart(null, null, null, pack.Project.SpecificationIndex, pack.Project.PlanOutline), pack.Project);
        Assert.Equal(
            (null, null, null, null, null),
            (pack.Step.EarlierWork, pack.Step.FilesToChange, pack.Step.ReadFiles, pack.Step.Feedback, pack.Step.HandOff));
    }

    [Fact]
    public void FR628_A_file_to_change_over_100_KB_is_named_but_not_included()
    {
        var limit = StepPack.MaxFileToChangeBytes;
        var text = StepPack.Build(Input() with { FilesToChange = [Present("ok.cs", new string('a', limit)), Present("big.cs", new string('b', limit + 1))] }).Step.FilesToChange!;

        Assert.Contains(new string('a', limit), text, StringComparison.Ordinal);
        Assert.Contains("----- big.cs: exists, but is too large to include (100001 bytes) -----", text, StringComparison.Ordinal);
        Assert.DoesNotContain("bbb", text, StringComparison.Ordinal);
    }

    [Fact]
    public void FR628_Read_files_share_40_KB_in_order_and_a_changed_file_is_not_repeated()
    {
        var pack = StepPack.Build(Input() with
        {
            FilesToChange = [Present("api.cs", "current")],
            ReadFiles =
            [
                Present("./api.cs", "current"),
                Present("one.cs", new string('1', 30_000)),
                Present("two.cs", new string('2', 10_001)),
                Present("three.cs", new string('3', 10_000)),
                new("gone.cs", WorkingFileState.Missing),
                new("logo.png", WorkingFileState.Binary),
            ],
        });
        var read = pack.Step.ReadFiles!;

        Assert.Contains(new string('1', 30_000), read, StringComparison.Ordinal);
        Assert.Contains(new string('3', 10_000), read, StringComparison.Ordinal);
        Assert.DoesNotContain("222", read, StringComparison.Ordinal);
        Assert.Contains("----- two.cs: not included", read, StringComparison.Ordinal);
        Assert.Contains("----- gone.cs: does not exist -----", read, StringComparison.Ordinal);
        Assert.Contains("----- logo.png: exists, but is not a text file -----", read, StringComparison.Ordinal);
        Assert.DoesNotContain("api.cs", read, StringComparison.Ordinal);
        Assert.Contains("current", pack.Step.FilesToChange!, StringComparison.Ordinal);
    }

    [Fact]
    public void FR628_FR633_Secrets_in_files_to_change_are_redacted_with_how_to_remove_them()
    {
        const string key = "AKIAIOSFODNN7EXAMPLE";
        string Files(string content) => StepPack.Build(Input() with { FilesToChange = [Present("api.cs", content)] }).Step.FilesToChange!;

        var secret = Files($"a\nvar k = \"{key}\";\nb\n");

        Assert.DoesNotContain(key, secret, StringComparison.Ordinal);
        Assert.Contains("write_file", secret, StringComparison.Ordinal);
        Assert.Contains("----- BEGIN api.cs -----\na\nvar k = \"[REDACTED:", secret, StringComparison.Ordinal);
        Assert.DoesNotContain("REDACTED", Files("a\nb\n"), StringComparison.Ordinal);

        // The advice works: the whole line that shows it can be replaced.
        var line = secret.Split('\n').Single(l => l.StartsWith("var k", StringComparison.Ordinal));
        Assert.Equal("a\nvar k = Env();\nb\n", Tevrin.Domain.RepoTools.RepoEdits.Replace($"a\nvar k = \"{key}\";\nb\n", line, "var k = Env();").Value);
    }

    [Fact]
    public void FR628_Secrets_in_read_files_are_redacted()
    {
        var read = StepPack.Build(Input() with { ReadFiles = [Present("k.ts", "ghp_abcdefghijklmnopqrstuvwxyz0123456789")] }).Step.ReadFiles!;

        Assert.Contains("[REDACTED:github_token]", read, StringComparison.Ordinal);
        Assert.DoesNotContain("ghp_", read, StringComparison.Ordinal);
    }

    [Fact]
    public void FR628_FR632_Feedback_summary_and_a_capped_hand_off_are_included()
    {
        var pack = StepPack.Build(Input() with { Feedback = "Fix it.", CodebaseSummary = "A monolith.", HandOff = new string('h', 5_000) });

        Assert.Equal("Fix it.", pack.Step.Feedback);
        Assert.Equal("A monolith.", pack.Project.CodebaseSummary);
        Assert.Equal(ContinuationRules.MaxHandOffLength, pack.Step.HandOff!.Length);
    }

    [Fact]
    public void FR628_A_dependency_without_a_manifest_or_notes_says_so()
    {
        var pack = StepPack.Build(Input() with { Steps = [Plan[0], Plan[1] with { Manifest = null, Notes = null }, Plan[3]] });

        Assert.Equal("Step 2: Invoice table\nFiles changed:\nnone recorded\nNotes: none", pack.Step.EarlierWork);
    }

    // ---------- FR-629: lookups ----------

    private static StepPackLookupResult Section(string? query, string? spec = null) => StepPackLookup.SpecSection(SpecificationIndex.Parse(spec ?? Spec), query);

    [Theory]
    [InlineData("FR-7", "### FR-7 Feature 7")]
    [InlineData("fr-07", "### FR-7 Feature 7")]
    [InlineData("FR-7: Feature 7", "### FR-7 Feature 7")]
    [InlineData("Data Models", "## 4. Data Models\nInvoice table.")]
    [InlineData("data-models", "## 4. Data Models\nInvoice table.")]
    public void FR629_A_spec_section_is_read_by_heading_key_or_requirement_id(string query, string start)
    {
        var result = Section(query);

        Assert.True(result.Found);
        Assert.StartsWith(start, result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void FR629_A_repeated_heading_gives_the_first_section_and_the_keys_of_the_others()
    {
        const string spec = "## Rules\nA\n## Rules\nB";

        Assert.Equal("## Rules\nA\n\n[Other sections have this title too. Their keys: rules-2]", Section("Rules", spec).Text);
        Assert.Equal("## Rules\nB", Section("rules-2", spec).Text);
    }

    [Theory]
    [InlineData("API Contrats", "- 5. API Contracts")]
    [InlineData("Testing", "- 9. Testing Strategy")]
    [InlineData("FR-14", "- FR-12: Feature 12")]
    [InlineData("zzz", "- 1. Overview")]
    [InlineData(null, "- 1. Overview")]
    public void FR629_A_missing_section_lists_close_matches(string? query, string match)
    {
        var result = Section(query);

        Assert.False(result.Found);
        Assert.StartsWith($"The specification has no heading or requirement \"{query}\". Close matches:\n", result.Text, StringComparison.Ordinal);
        Assert.Contains(match, result.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void FR629_A_lookup_in_an_empty_specification_just_says_no() =>
        Assert.Equal("The specification has no heading or requirement \"API\".", Section("API", "").Text);

    [Fact]
    public void FR629_A_plan_step_is_read_by_number_with_its_status_and_work()
    {
        var done = StepPackLookup.PlanStep(Plan, 2);
        var pending = StepPackLookup.PlanStep(Plan, 3);

        Assert.True(done.Found);
        Assert.StartsWith("Status: completed\nStep 2: Invoice table\n", done.Text, StringComparison.Ordinal);
        Assert.Contains("Task two text.", done.Text, StringComparison.Ordinal);
        Assert.EndsWith("Notes: Added the table.", done.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Files changed", pending.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void FR629_A_missing_plan_step_lists_the_nearest_ones()
    {
        var result = StepPackLookup.PlanStep(Plan, 7);

        Assert.False(result.Found);
        Assert.Equal("The plan has no step 7. Close matches:\n- 1. Scaffold\n- 2. Invoice table\n- 3. Invoice page\n- 4. Invoice endpoint", result.Text);
        Assert.Equal("The plan has no step 1.", StepPackLookup.PlanStep([], 1).Text);
    }
}
