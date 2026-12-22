using System.Text;
using System.Text.RegularExpressions;
using Tevrin.Domain.Agents;
using Tevrin.Domain.Entities;
using Tevrin.Domain.Specs;
using Tevrin.Domain.Stack;
using Tevrin.Engine.Domain.Artifacts;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Execution;

/// <summary>
/// A plan step as the step pack sees it (FR-628): its plan entry, its status and, once it ran, what it changed
/// (<see cref="Manifest"/>) and its <see cref="Notes"/>.
/// </summary>
public sealed record StepPackStep(
    int Number, string Title, StepStatus Status, IReadOnlyList<int> Dependencies, string Task, IReadOnlyList<DeclaredFile> Files)
{
    /// <summary>The specialist that runs the step; it decides the default sections (<see cref="StepPack.DefaultSections"/>).</summary>
    public string? AgentKey { get; init; }

    public IReadOnlyList<string> Covers { get; init; } = [];

    /// <summary>The specification headings the step names (FR-635); empty for older plans.</summary>
    public IReadOnlyList<string> Sections { get; init; } = [];

    /// <summary>The files the step reads but doesn't change (FR-635).</summary>
    public IReadOnlyList<string> Reads { get; init; } = [];

    /// <summary>The shared resources the step names (FR-635).</summary>
    public IReadOnlyList<string> Shared { get; init; } = [];

    public string? UserInstructions { get; init; }

    public string? Notes { get; init; }

    public IReadOnlyList<FileManifestEntry>? Manifest { get; init; }
}

/// <summary>Everything a step pack is built from (FR-628, §4.135).</summary>
public sealed record StepPackInput
{
    /// <summary>The project brief; its summary is at most <see cref="StepPack.MaxBriefLength"/> characters.</summary>
    public required string? ProjectBrief { get; init; }

    /// <summary>The project rules (<see cref="CodeGeneration.ProjectRules"/>).</summary>
    public required string? ProjectRules { get; init; }

    public required SpecificationIndex Specification { get; init; }

    /// <summary>Every step of the plan.</summary>
    public required IReadOnlyList<StepPackStep> Steps { get; init; }

    /// <summary>The step the pack is for; it must be one of <see cref="Steps"/>.</summary>
    public required int StepNumber { get; init; }

    /// <summary>The current content of the files the step changes.</summary>
    public IReadOnlyList<WorkingFileContent> FilesToChange { get; init; } = [];

    /// <summary>The current content of the step's <see cref="StepPackStep.Reads"/>.</summary>
    public IReadOnlyList<WorkingFileContent> ReadFiles { get; init; } = [];

    /// <summary>The findings of a rejected attempt (<see cref="CodeGeneration.RetryFeedback(IReadOnlyList{GuardianViolation}?, StepStartPoint)"/>).</summary>
    public string? Feedback { get; init; }

    /// <summary>Set only for a project that started from existing code.</summary>
    public string? CodebaseSummary { get; init; }

    /// <summary>What the conversation before a continuation left behind (FR-632).</summary>
    public string? HandOff { get; init; }
}

/// <summary>
/// The part of the pack that is byte-identical for every step of a plan in one state (§4.134 part 3), in prompt order. The
/// outline is last because step statuses change it. A <c>null</c> part has nothing to say.
/// </summary>
public sealed record StepPackProjectPart(string? Brief, string? Rules, string? CodebaseSummary, string? SpecificationIndex, string PlanOutline);

/// <summary>
/// The step's own part of the pack (§4.134 part 4), in prompt order. <see cref="WholeSpecification"/> is set instead of
/// <see cref="CoveredRequirements"/> and <see cref="Sections"/> when the step doesn't say what it needs.
/// </summary>
public sealed record StepPackStepPart(
    string ThisStep,
    string? WholeSpecification,
    string? CoveredRequirements,
    string? Sections,
    string? EarlierWork,
    string? FilesToChange,
    string? ReadFiles,
    string? Feedback,
    string? HandOff);

/// <summary>
/// FR-628, §4.135: what an execution agent is given instead of the whole specification and plan: an index of everything, and
/// the full text of only what its step covers. Pure: the same input always gives the same text.
/// </summary>
public sealed partial record StepPack(StepPackProjectPart Project, StepPackStepPart Step)
{
    public const int MaxBriefLength = 2_000;

    /// <summary>A file to change larger than this (UTF-8 bytes) isn't included.</summary>
    public const int MaxFileToChangeBytes = CodeGeneration.MaxExistingFileBytes;

    /// <summary>The UTF-8 bytes of all read files together.</summary>
    public const int MaxReadFilesBytes = 40_000;

    /// <summary>When the covered requirements and the sections together are longer than this, the sections are only listed.</summary>
    public const int MaxCoveredLength = 60_000;

    public static StepPack Build(StepPackInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var step = input.Steps.FirstOrDefault(s => s.Number == input.StepNumber)
            ?? throw new ArgumentException($"Step {StepPackText.Number(input.StepNumber)} is not in the plan.", nameof(input));
        var project = new StepPackProjectPart(
            StepPackText.NullIfBlank(input.ProjectBrief) is { } brief ? StepPackText.Cap(brief, MaxBriefLength) : null,
            StepPackText.NullIfBlank(input.ProjectRules),
            StepPackText.NullIfBlank(input.CodebaseSummary),
            StepPackText.NullIfBlank(input.Specification.Render()),
            PlanOutline(input.Steps));
        var (whole, covered, sections) = Specification(input.Specification, step);
        return new StepPack(project, new StepPackStepPart(
            StepPackText.Entry(step),
            whole,
            covered,
            sections,
            EarlierWork(step, input.Steps),
            FilesToChangeText(input),
            ReadFilesText(input),
            StepPackText.NullIfBlank(input.Feedback),
            ContinuationRules.CapHandOff(input.HandOff)));
    }

    /// <summary>§4.135 "Plan outline": one line per step with its number, title, status and dependencies.</summary>
    public static string PlanOutline(IEnumerable<StepPackStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return string.Join('\n', steps.OrderBy(s => s.Number).Select(s =>
            $"{StepPackText.Number(s.Number)}. {CodeGeneration.OneLine(s.Title)} [{s.Status.ToWire()}], depends on: {StepPackText.Dependencies(s)}"));
    }

    /// <summary>
    /// §4.135: the sections of a step that names none, from its agent: Data for a data step, API for a backend step, Pages for
    /// a frontend step; none for any other. The headings are found by how their title starts, at the highest level that has one,
    /// so both the standard sections ("Data Models", "API Contracts", "Design System &amp; UI/UX") and a stack's own count.
    /// </summary>
    public static IReadOnlyList<SpecHeading> DefaultSections(SpecificationIndex specification, string? agentKey)
    {
        ArgumentNullException.ThrowIfNull(specification);
        var pattern = agentKey switch
        {
            StackAgents.DataEngineer => DataTitle(),
            StackAgents.BackendEngineer => ApiTitle(),
            StackAgents.FrontendEngineer => PagesTitle(),
            _ => null,
        };
        var matches = pattern is null ? [] : specification.Headings.Where(h => pattern.IsMatch(SpecSections.Normalise(h.Title))).ToList();
        return matches.Count == 0 ? [] : [.. matches.Where(h => h.Level == matches.Min(m => m.Level))];
    }

    private static (string? Whole, string? Covered, string? Sections) Specification(SpecificationIndex specification, StepPackStep step)
    {
        var covers = step.Covers.Where(c => !string.IsNullOrWhiteSpace(c))
            .Select(c => RequirementParser.NormaliseId(c) ?? CodeGeneration.OneLine(c)).Distinct(StringComparer.Ordinal).ToList();
        var names = step.Sections.Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
        var requirements = covers.Select(specification.FindRequirement).OfType<IndexedRequirement>().ToList();
        var named = names.SelectMany(specification.FindHeadings).ToList();
        if (requirements.Count == 0 && named.Count == 0)
        {
            // Nothing named, or nothing that exists: the whole specification, as before 1.1.0.
            return (StepPackText.NullIfBlank(specification.Markdown), null, null);
        }

        var chosen = names.Count == 0 ? DefaultSections(specification, step.AgentKey) : named;
        List<SpecHeading> headings =
        [
            .. chosen.Distinct().Where(h => !chosen.Any(o => o.Line < h.Line && h.Line < o.EndLine)).OrderBy(h => h.Line),
        ];
        var covered = requirements.Select(r => r.Text)
            .Concat(covers.Where(c => specification.FindRequirement(c) is null).Select(c => $"{c}: not in the specification."));
        var texts = headings.Select(specification.SectionText).ToList();
        var tooLong = requirements.Sum(r => r.Text.Length) + texts.Sum(t => t.Length) > MaxCoveredLength;
        var sections = tooLong && headings.Count > 0
            ? [$"Too long to include. Read what you need with {StepPackLookup.ReadSpecSectionTool}:\n{StepPackText.List(headings.Select(h => h.Title))}"]
            : texts;
        var missing = names.Where(n => specification.FindHeadings(n).Count == 0)
            .Select(n => $"\"{CodeGeneration.OneLine(n)}\": no such heading in the specification.");
        return (null, Join(covered), Join(sections.Concat(missing)));
    }

    private static string? EarlierWork(StepPackStep step, IReadOnlyList<StepPackStep> steps) =>
        Join(steps.Where(s => step.Dependencies.Contains(s.Number)).OrderBy(s => s.Number)
            .Select(s => $"Step {StepPackText.Number(s.Number)}: {CodeGeneration.OneLine(s.Title)}\n{StepPackText.Work(s)}"));

    /// <summary>
    /// The files to change with secrets redacted, as <c>read_file</c> does: a rejected attempt's edits may hold one. When
    /// something is redacted, a note says how to take it out.
    /// </summary>
    private static string? FilesToChangeText(StepPackInput input)
    {
        List<WorkingFileContent> files = [.. input.FilesToChange.Select(CapFile)];
        List<WorkingFileContent> shown = [.. files.Select(f => f.Content is { } content ? f with { Content = SecretScanner.Redact(content) } : f)];
        var text = CodeGeneration.ExistingCode(shown);
        return shown.SequenceEqual(files) ? text : $"{RedactedNote}\n\n{text}";
    }

    private const string RedactedNote =
        "[REDACTED:...] stands for a secret in the file; it is not in the file's text, so never write it. To remove a secret, "
        + "replace the file with write_file, or use edit_file with an oldText of the whole lines that show it. To change something else, use passages without it.";

    private static WorkingFileContent CapFile(WorkingFileContent file) =>
        file.State == WorkingFileState.Present && Bytes(file) is var bytes and > MaxFileToChangeBytes
            ? new WorkingFileContent(file.Path, WorkingFileState.TooLarge, Length: bytes)
            : file;

    /// <summary>The read files in order while they fit; one that doesn't is named, and a later smaller one may still fit. Secrets
    /// are redacted, as <c>read_file</c> does. A file the step also changes is only in the files to change.</summary>
    private static string? ReadFilesText(StepPackInput input)
    {
        var changed = input.FilesToChange.Select(f => PathRules.Normalize(f.Path)).ToHashSet(StringComparer.Ordinal);
        var left = MaxReadFilesBytes;
        var parts = new List<string>();
        foreach (var file in input.ReadFiles.DistinctBy(f => PathRules.Normalize(f.Path)).Where(f => !changed.Contains(PathRules.Normalize(f.Path))))
        {
            var path = PathRules.Normalize(file.Path);
            if (file.State == WorkingFileState.Missing)
            {
                parts.Add($"----- {path}: does not exist -----");
                continue;
            }

            if (file.State == WorkingFileState.Present)
            {
                var redacted = file with { Content = SecretScanner.Redact(ContentHash.NormaliseLineEndings(file.Content ?? string.Empty)) };
                var bytes = Bytes(redacted);
                if (bytes > left)
                {
                    parts.Add($"----- {path}: not included, the files to read are too long together; use read_file -----");
                    continue;
                }

                left -= bytes;
                parts.Add(CodeGeneration.ExistingCode([redacted])!);
                continue;
            }

            parts.Add(CodeGeneration.ExistingCode([file])!);
        }

        return Join(parts);
    }

    private static int Bytes(WorkingFileContent file) => Encoding.UTF8.GetByteCount(ContentHash.NormaliseLineEndings(file.Content ?? string.Empty));

    private static string? Join(IEnumerable<string> parts) => StepPackText.NullIfBlank(string.Join("\n\n", parts));

    // "Data Models", "Data Model & Migrations", "Database"; not "Data Sources & Consumed APIs" or "Data Protection".
    [GeneratedRegex(@"^(?:data$|data\s+(?:models?|layer|schema|access|storage)\b|databases?\b|persistence\b|schema\b)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex DataTitle();

    [GeneratedRegex(@"^(?:(?:rest|http|web|backend)\s+)?(?:apis?|endpoints?)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ApiTitle();

    [GeneratedRegex(@"^(?:pages?|screens?|routes?|design system|ui|user interface)\b", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 1000)]
    private static partial Regex PagesTitle();
}
