using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Pipelines;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Execution;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Infrastructure.Git;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Agents;

/// <summary>What a step attempt's packs and lookups are built from (FR-628, FR-629), read once per attempt.</summary>
public sealed record StepPackMaterial(
    string? ProjectBrief,
    string ProjectRules,
    string? CodebaseSummary,
    SpecificationIndex Specification,
    IReadOnlyList<StepPackStep> Steps,
    IReadOnlyList<InputArtifactRef> InputArtifacts)
{
    /// <summary>FR-629: the answer of <c>read_spec_section</c>; for something that doesn't exist it names the closest matches.</summary>
    public string SpecSection(string query) => StepPackLookup.SpecSection(Specification, query).Text;

    /// <summary>FR-629: the answer of <c>read_plan_step</c>.</summary>
    public string? PlanStep(string number) =>
        int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var step) ? StepPackLookup.PlanStep(Steps, step).Text : null;
}

/// <summary>
/// FR-628, §4.135: reads what a step pack is built from, and builds the pack of one conversation from the files as they are
/// in the step's checkout. The pure rules are <see cref="StepPack"/>.
/// </summary>
public sealed class StepPackLoader(TevrinDbContext db, AgentJobInputs inputs, IWorkingCopies workingCopies, IStepCheckouts checkouts)
{
    public async Task<StepPackMaterial> LoadAsync(Project project, Guid planId, IReadOnlyList<ExecutionStep> steps, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(steps);
        var request = await inputs.CurrentAsync(project.Id, SdlcArtifacts.ProjectRequest, cancellationToken);
        var spec = await inputs.CurrentAsync(project.Id, SdlcArtifacts.TechnicalSpecification, cancellationToken);
        var plan = await db.Artifacts.Sdlc().AsNoTracking().FirstAsync(a => a.Id == planId, cancellationToken);

        // §4.135: only a project that started from existing code gets the summary of that code.
        var imported = await db.ReleaseVersions.AsNoTracking()
            .AnyAsync(v => v.ProjectId == project.Id && v.Status == ReleaseVersionStatus.Imported, cancellationToken);
        var summary = imported ? await inputs.CurrentAsync(project.Id, SdlcArtifacts.CodebaseSummary, cancellationToken) : null;
        var rules = await workingCopies.ReadRulesAsync(project.Id, cancellationToken);
        var notes = await NotesAsync(steps, cancellationToken);
        return new StepPackMaterial(
            request?.Content,
            CodeGeneration.ProjectRules(project.MaxFilesPerStep, rules),
            summary?.Content,
            SpecificationIndex.Parse(spec?.Content),
            [.. steps.Select(s => ToPackStep(s, notes.GetValueOrDefault(s.Id)))],
            [.. new[] { request, spec, plan, summary }.OfType<Artifact>().Select(AgentJobInputs.Ref)]);
    }

    /// <summary>The pack of a conversation of <paramref name="step"/> that starts now in <paramref name="checkout"/>.</summary>
    public async Task<StepPack> BuildAsync(StepPackMaterial material, ExecutionStep step, StepCheckout checkout, string? feedback, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(material);
        ArgumentNullException.ThrowIfNull(step);
        return StepPack.Build(new StepPackInput
        {
            ProjectBrief = material.ProjectBrief,
            ProjectRules = material.ProjectRules,
            CodebaseSummary = material.CodebaseSummary,
            Specification = material.Specification,
            Steps = material.Steps,
            StepNumber = step.StepNumber,
            FilesToChange = await checkouts.ReadAsync(checkout, step.DeclaredFiles.Select(f => f.Path), cancellationToken),
            ReadFiles = await checkouts.ReadAsync(checkout, (step.Reads ?? []).Where(p => !PathRules.IsUnsafe(PathRules.Normalize(p))), cancellationToken),
            Feedback = feedback,
            HandOff = step.HandOff,
        });
    }

    /// <summary>The Code Generator's prompt values for <paramref name="pack"/> (prompt v6, §4.134 parts 3 and 4).</summary>
    public static IReadOnlyDictionary<string, string?> PromptValues(StepPack pack, Project project, int stepNumber)
    {
        ArgumentNullException.ThrowIfNull(pack);
        ArgumentNullException.ThrowIfNull(project);
        return new Dictionary<string, string?>
        {
            ["PROJECT_REQUEST"] = pack.Project.Brief,
            ["PROJECT_RULES"] = pack.Project.Rules,
            ["CODEBASE_SUMMARY"] = pack.Project.CodebaseSummary,
            ["SPECIFICATION_INDEX"] = pack.Project.SpecificationIndex,
            ["PLAN_OUTLINE"] = pack.Project.PlanOutline,
            ["MAX_FILES_PER_STEP"] = project.MaxFilesPerStep.ToString(CultureInfo.InvariantCulture),
            ["STEP_NUMBER"] = stepNumber.ToString(CultureInfo.InvariantCulture),
            ["THIS_STEP"] = pack.Step.ThisStep,
            ["TECHNICAL_SPECIFICATION"] = pack.Step.WholeSpecification,
            ["COVERED_REQUIREMENTS"] = pack.Step.CoveredRequirements,
            ["SPECIFICATION_SECTIONS"] = pack.Step.Sections,
            ["EARLIER_WORK"] = pack.Step.EarlierWork,
            ["EXISTING_CODE"] = pack.Step.FilesToChange,
            ["FILES_TO_READ"] = pack.Step.ReadFiles,
            ["HAND_OFF"] = pack.Step.HandOff,
        };
    }

    /// <summary>§4.135 "Earlier work": the final notes of each completed step, from its accepted attempt's agent run.</summary>
    private async Task<Dictionary<Guid, string?>> NotesAsync(IReadOnlyList<ExecutionStep> steps, CancellationToken cancellationToken)
    {
        var completed = steps.Where(s => s.Status == StepStatus.Completed).Select(s => s.Id).ToList();
        if (completed.Count == 0)
        {
            return [];
        }

        var answers = await db.ExecutionStepAttempts.AsNoTracking()
            .Where(a => completed.Contains(a.StepId) && a.Outcome == StepAttemptOutcome.Accepted)
            .Join(db.AgentRuns.AsNoTracking(), a => a.AgentRunId, r => (Guid?)r.Id, (a, r) => new { a.StepId, a.Attempt, r.Output })
            .ToListAsync(cancellationToken);
        return answers.GroupBy(a => a.StepId)
            .ToDictionary(g => g.Key, g => StepConversation.Notes(SdlcAgentRuns.ReadOutput(g.MaxBy(a => a.Attempt)!.Output)?.Text));
    }

    private static StepPackStep ToPackStep(ExecutionStep step, string? notes) =>
        new(step.StepNumber, step.Title, step.Status, step.Dependencies, step.Task, step.DeclaredFiles)
        {
            AgentKey = step.AgentKey,
            Covers = step.Covers,
            Sections = step.Sections ?? [],
            Reads = step.Reads ?? [],
            Shared = step.Shared ?? [],
            UserInstructions = step.UserInstructions,
            Notes = notes,
            Manifest = step.FileManifest,
        };
}
