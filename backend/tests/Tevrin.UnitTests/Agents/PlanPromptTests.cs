using System.Globalization;
using System.Text.RegularExpressions;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Sdlc;
using Tevrin.Domain.Stack;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Infrastructure.Agents;

namespace Tevrin.UnitTests.Agents;

/// <summary>FR-635: the plan generator's prompt and the plan validator say the same, so a plan that follows the prompt passes.</summary>
public partial class PlanPromptTests
{
    private const int MaxFiles = 10;

    private static readonly PromptTemplate Template = new EmbeddedPromptLibrary().Template(SdlcAgents.PlanGenerator);

    /// <summary>A specification with the headings the spec generator's prompt requires, and two requirements.</summary>
    private static readonly SpecificationIndex Specification = SpecificationIndex.Parse(string.Join(
        "\n\n",
        NumberedHeading().Matches(new EmbeddedPromptLibrary().Template(SdlcAgents.SpecGenerator).System)
            .Select(m => m.Value.Contains("Functional Requirements", StringComparison.Ordinal)
                ? m.Value + "\n\n### FR-1: List orders\n\nText.\n\n### FR-2: Price an order\n\nText."
                : m.Value + "\n\nText.")));

    private static readonly PlanAgents Generated = PlanAgents.None with
    {
        References = new PlanReferences(Specification, new HashSet<string>(StringComparer.Ordinal) { "README.md" }),
    };

    private static string ExampleJson => Template.System[Template.System.IndexOf("{\"steps\"", StringComparison.Ordinal)..];

    private static List<PlanStep> Example()
    {
        var plan = PlanDocument.ParseAgentOutput(ExampleJson, MaxFiles, Generated);
        Assert.True(plan.IsSuccess, plan.Error?.Message);
        return [.. plan.Value];
    }

    [Fact]
    public void FR635_The_prompts_own_example_is_valid_and_its_steps_2_and_3_may_run_together()
    {
        var plan = Example();

        Assert.Equal(3, plan.Count);
        Assert.All(plan, s => Assert.True(s.Sections is not null && s.Read is not null && s.Shared is not null));
        Assert.Null(PlanStepFields.OneAtATimeWarning(plan));
        StepState[] states =
        [
            .. plan.Select(s => new StepState(s.Number, s.Number == 1 ? StepStatus.Completed : StepStatus.Pending, s.Dependencies, [.. s.Files.Select(f => f.Path)])
            {
                Reads = s.Read!,
                Shared = StackSharedResources.Effective(null, s.Shared, s.Files.Select(f => f.Path)),
                UsesPlanFields = PlanStepFields.AreDeclared(s.Sections, s.Read, s.Shared),
            }),
        ];
        Assert.False(ParallelSteps.RunsOneAtATime(states));
        Assert.Equal([2, 3], ParallelSteps.NextStarts(states, new StepStartLimits(2)));
    }

    /// <summary>The rule in the prompt's words, how to break it in the example, and what the validator then says.</summary>
    public static TheoryData<string, string, string> Rules() => new()
    {
        { "numbered 1..n in order with no gaps", "gap", "Steps must be numbered 1..n in order" },
        { "with no gaps, at most 100.", "too-many-steps", "100" },
        { "`dependencies` lists only **earlier** steps, each once", "later-dependency", "dependencies must point to earlier steps" },
        { "`dependencies` lists only **earlier** steps, each once", "repeated-dependency", "lists a dependency more than once" },
        { "at least one and at most 10 files per step", "no-files", "declares no files" },
        { "at least one and at most 10 files per step", "too-many-files", "at most 10 are allowed per step" },
        { "declares every file the step will touch, each once", "repeated-file", "more than once" },
        { "A file is created by exactly one step", "created-twice", "is declared as created by step 2 and again by step 3" },
        { "A later step may `modify` it and must then depend (directly or through other steps) on the step that created it", "modify-unlinked", "created by step 2, but doesn't depend on step 2" },
        { "When two steps change the same file, the later one must depend (directly or through other steps) on the earlier one", "same-file", "Steps 2 and 3 both change 'README.md'; make step 3 depend on step 2." },
        { "It is never empty", "no-covers", "Step 2 has no \"covers\"" },
        { "lists the ids (`FR-n`) of the requirements", "bad-id", "which is not a requirement ID (FR-n)" },
        { "headings of the specification the step needs, exactly as written there", "unknown-section", "is not a heading of the specification; copy a heading exactly, or leave it out." },
        { "files already in the repository, or files created by a step this one depends on", "missing-read", "is not in the repository and no earlier step creates it" },
        { "files already in the repository, or files created by a step this one depends on", "unlinked-read", "created by step 2, but doesn't depend on step 2" },
        { "files already in the repository, or files created by a step this one depends on", "later-read", "Step 2 reads 'src/pricing/price.ts' before step 3 creates it." },
        { "Never a file the step creates itself", "own-read", "which it creates itself" },
        { "never start with `/`, `./` or contain `..`", "unsafe-path", "declares an invalid path" },
        { "Never declare protected paths", "protected-path", "declares the protected path" },
        { "Without a stack composition every step has `\"agent\": \"generalist\"`", "other-agent", "without a stack every step is \"generalist\"" },
    };

    [Theory]
    [MemberData(nameof(Rules))]
    public void FR635_The_listed_plan_rules_of_the_prompt_are_ones_the_validator_enforces(string inPrompt, string broken, string reason)
    {
        Assert.Contains(inPrompt, OneLine(Rendered()), StringComparison.Ordinal);

        var result = PlanValidator.Validate(Break(Example(), broken), MaxFiles, allowProtectedPaths: false, Generated);

        // The retry's feedback names the broken rule, and nothing else.
        Assert.Contains(reason, Assert.Single(result.Error!.Details), StringComparison.Ordinal);
        Assert.Contains(reason, PlanDocument.CorrectiveFeedback(result.Error), StringComparison.Ordinal);
    }

    [Fact]
    public void FR635_The_prompt_names_the_validators_limit_and_the_shared_kinds()
    {
        var prompt = OneLine(Rendered());

        Assert.Contains($"at most {PlanValidator.MaxSteps.ToString(CultureInfo.InvariantCulture)}.", prompt, StringComparison.Ordinal);
        Assert.Contains($"about {(StepPack.MaxReadFilesBytes / 1000).ToString(CultureInfo.InvariantCulture)} KB in all", prompt, StringComparison.Ordinal);
        Assert.All(
            [StackSharedResources.Lockfile, StackSharedResources.Migrations, StackSharedResources.GeneratedCode, StackSharedResources.Registration],
            kind => Assert.Contains($"`{kind}`", prompt, StringComparison.Ordinal));
        Assert.Contains("Always write `sections`, `read` and `shared`, with `[]`", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void FR635_The_plan_prompts_version_is_raised() => Assert.Equal("8", Template.Version);

    private static List<PlanStep> Break(List<PlanStep> plan, string how)
    {
        var (second, third) = (plan[1], plan[2]);
        DeclaredFile readme = new("README.md", FileAction.Modify);
        switch (how)
        {
            case "too-many-steps": plan.AddRange(Enumerable.Range(4, PlanValidator.MaxSteps - 2).Select(n => third with { Number = n, Files = [new DeclaredFile($"src/s{n}.ts", FileAction.Create)] })); break;
            case "gap": plan[2] = third with { Number = 4 }; break;
            case "later-dependency": plan[1] = second with { Dependencies = [1, 3] }; break;
            case "repeated-dependency": plan[1] = second with { Dependencies = [1, 1] }; break;
            case "no-files": plan[2] = third with { Files = [] }; break;
            case "too-many-files": plan[2] = third with { Files = [.. Enumerable.Range(1, MaxFiles + 1).Select(n => new DeclaredFile($"src/f{n}.ts", FileAction.Create))] }; break;
            case "repeated-file": plan[2] = third with { Files = [.. third.Files, third.Files[0]] }; break;
            case "created-twice": plan[2] = third with { Files = [second.Files[0]], Dependencies = [1, 2] }; break;
            case "modify-unlinked": plan[2] = third with { Files = [second.Files[0] with { Action = FileAction.Modify }] }; break;
            case "same-file":
                plan[1] = second with { Files = [.. second.Files, readme] };
                plan[2] = third with { Files = [.. third.Files, readme] };
                break;
            case "no-covers": plan[1] = second with { Covers = [] }; break;
            case "bad-id": plan[1] = second with { Covers = ["FR-1", "Orders"] }; break;
            case "unknown-section": plan[1] = second with { Sections = ["Storage"] }; break;
            case "missing-read": plan[1] = second with { Read = ["src/gone.ts"] }; break;
            case "unlinked-read": plan[2] = third with { Read = [second.Files[0].Path] }; break;
            case "later-read": plan[1] = second with { Read = [third.Files[0].Path] }; break;
            case "own-read": plan[1] = second with { Read = [second.Files[0].Path] }; break;
            case "unsafe-path": plan[2] = third with { Files = [new DeclaredFile("../price.ts", FileAction.Create)] }; break;
            case "protected-path": plan[2] = third with { Files = [new DeclaredFile("package-lock.json", FileAction.Create)] }; break;
            case "other-agent": plan[2] = third with { Agent = "backend-engineer" }; break;
            default: throw new ArgumentOutOfRangeException(nameof(how), how, "Unknown.");
        }

        return plan;
    }

    private static string Rendered() => Template.Render(new Dictionary<string, string?>
    {
        ["PROJECT_REQUEST"] = "request",
        ["TECHNICAL_SPECIFICATION"] = "specification",
        ["MAX_FILES_PER_STEP"] = MaxFiles.ToString(CultureInfo.InvariantCulture),
    }).Value.System;

    private static string OneLine(string text) => Whitespace().Replace(text, " ");

    [GeneratedRegex(@"^## \d+\. .+$", RegexOptions.CultureInvariant | RegexOptions.Multiline, matchTimeoutMilliseconds: 1000)]
    private static partial Regex NumberedHeading();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex Whitespace();
}
