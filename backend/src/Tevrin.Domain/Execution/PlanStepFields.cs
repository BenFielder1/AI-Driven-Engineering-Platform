using System.Globalization;
using Tevrin.Domain.Common;

namespace Tevrin.Domain.Execution;

/// <summary>
/// FR-635: what a new plan's <c>sections</c> and <c>read</c> are checked against. <c>null</c> means unknown, and then existence
/// isn't checked. Set it (<see cref="PlanAgents.References"/>) when an implementation plan is generated or edited; leave it out
/// when a stored plan is read, so a plan that was accepted once stays valid. <paramref name="RepoFiles"/> needs an ordinal set:
/// one that ignores case has already lost the second of two files whose names differ only by case.
/// </summary>
public sealed record PlanReferences(SpecificationIndex? Specification, IReadOnlySet<string>? RepoFiles)
{
    /// <summary>Whether an Owner edited the plan; otherwise an agent has just generated it.</summary>
    public bool EditedByOwner { get; init; }

    /// <summary>
    /// For an edit: whether an earlier version of the plan had any of the fields (<see cref="PlanStepFields.AreUsed"/>). Then the
    /// rules stay on when the edit removes them.
    /// </summary>
    public bool EarlierPlanUsedFields { get; init; }
}

/// <summary>
/// FR-635: the rules of the plan fields for small steps (<see cref="PlanStep.Sections"/>, <see cref="PlanStep.Read"/>,
/// <see cref="PlanStep.Shared"/>). They apply when <see cref="PlanAgents.References"/> is set:
/// <list type="bullet">
/// <item>two steps that change one file depend on each other: in every generated plan, and in an edited one that has a field
/// (even an empty one) or whose earlier version had;</item>
/// <item><c>covers</c> is set: in a plan that has a field, or whose earlier version had;</item>
/// <item><c>sections</c> and <c>read</c> exist: wherever they are given.</item>
/// </list>
/// A plan with none of the fields runs one step at a time (<see cref="OneAtATimeWarning"/>). An older plan stays valid when edited.
/// </summary>
public static class PlanStepFields
{
    /// <summary>The code of <see cref="OneAtATimeWarning"/>.</summary>
    public const string OneAtATimeCode = "PLAN_ONE_STEP_AT_A_TIME";

    /// <summary>The warning for a generated plan with none of the fields on any step, or <c>null</c>.</summary>
    public static ValidationWarning? OneAtATimeWarning(IReadOnlyList<PlanStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return steps.Count == 0 || AreUsed(steps)
            ? null
            : new ValidationWarning(
                OneAtATimeCode,
                "The plan's steps will run one at a time, because no step names the sections, files to read or shared resources it needs.",
                []);
    }

    /// <summary>Whether a step has any of the fields. An empty list counts: the plan says there is nothing to name.</summary>
    public static bool AreDeclared(IReadOnlyList<string>? sections, IReadOnlyList<string>? read, IReadOnlyList<string>? shared) =>
        sections is not null || read is not null || shared is not null;

    /// <summary>Whether any step of the plan has any of the fields.</summary>
    public static bool AreUsed(IEnumerable<PlanStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        return steps.Any(s => AreDeclared(s.Sections, s.Read, s.Shared));
    }

    /// <summary>The step with its fields trimmed, normalised and without repeats. An unsafe path is refused in any plan.</summary>
    internal static PlanStep Normalise(PlanStep step, List<string> reasons)
    {
        List<string>? read = null;
        foreach (var file in step.Read ?? [])
        {
            var path = PathRules.Normalize(file);
            if (PathRules.IsUnsafe(path))
            {
                reasons.Add($"Step {Number(step.Number)} reads an invalid path '{PlanValidator.Display(path)}'.");
            }
            else if (read?.Contains(path, StringComparer.Ordinal) != true)
            {
                (read ??= []).Add(path);
            }
        }

        return step with { Sections = Trimmed(step.Sections), Read = step.Read is null ? null : read ?? [], Shared = Trimmed(step.Shared) };
    }

    /// <summary>
    /// The steps with each <c>read</c> path spelled as the file it names, in the repository or created by the plan: matching
    /// ignores case, but the file is read later by its exact name. A path that fits several files and none exactly is refused.
    /// </summary>
    internal static List<PlanStep> SpellReads(List<PlanStep> steps, PlanReferences? references, List<string> reasons)
    {
        if (references is null || steps.All(s => s.Read is not { Count: > 0 }))
        {
            return steps;
        }

        var files = (references.RepoFiles ?? Enumerable.Empty<string>())
            .Concat(steps.SelectMany(s => s.Files).Where(f => f.Action == FileAction.Create).Select(f => f.Path))
            .Distinct(StringComparer.Ordinal)
            .ToLookup(p => p, StringComparer.OrdinalIgnoreCase);
        return
        [
            .. steps.Select(step =>
            {
                if (step.Read is null)
                {
                    return step;
                }

                var read = new List<string>();
                foreach (var path in step.Read)
                {
                    var matches = files[path].Order(StringComparer.Ordinal).ToList();
                    if (matches.Count > 1 && !matches.Contains(path, StringComparer.Ordinal))
                    {
                        reasons.Add($"Step {Number(step.Number)} reads '{path}', which could be {string.Join(" or ", matches.Select(m => $"'{m}'"))}; use the exact name.");
                        continue;
                    }

                    read.Add(matches.Count == 1 ? matches[0] : path);
                }

                return step with { Read = [.. read.Distinct(StringComparer.Ordinal)] };
            }),
        ];
    }

    /// <summary>Why normalised steps break the rules that apply to them.</summary>
    internal static IEnumerable<string> Reasons(IReadOnlyList<PlanStep> steps, PlanReferences? references)
    {
        if (references is null)
        {
            return [];
        }

        var usesFields = AreUsed(steps) || references.EarlierPlanUsedFields;
        var earlier = PlanDependencies.Closure(steps);
        return
        [
            .. steps.SelectMany(s => StepReasons(s, steps, earlier, references, needsCovers: usesFields)),
            .. usesFields || !references.EditedByOwner ? SameFileReasons(steps, earlier) : [],
        ];
    }

    private static IEnumerable<string> StepReasons(
        PlanStep step, IReadOnlyList<PlanStep> steps, Dictionary<int, HashSet<int>> earlier, PlanReferences references, bool needsCovers)
    {
        // A specification without requirement IDs has nothing to cover, and a step Tevrin added implements no requirement.
        if (needsCovers && step.Covers.Count == 0 && step.AddedBy != PlanStep.AddedByTevrin && references.Specification is not { Requirements.Count: 0 })
        {
            yield return $"Step {Number(step.Number)} has no \"covers\"; name the requirements (FR-n) it implements.";
        }

        foreach (var section in step.Sections ?? [])
        {
            if (references.Specification is { } specification && specification.FindHeadings(section).Count == 0)
            {
                yield return $"Step {Number(step.Number)} names the section '{CodeGeneration.OneLine(section)}', which is not a heading of the specification; copy a heading exactly, or leave it out.";
            }
        }

        foreach (var path in step.Read ?? [])
        {
            if (references.RepoFiles?.Contains(path) == true)
            {
                continue;
            }

            var creator = steps.FirstOrDefault(s => s.Files.Any(f => f.Action == FileAction.Create && f.Path == path));
            if (creator is null)
            {
                if (references.RepoFiles is not null)
                {
                    yield return $"Step {Number(step.Number)} reads '{path}', which is not in the repository and no earlier step creates it.";
                }
            }
            else if (!earlier[step.Number].Contains(creator.Number))
            {
                yield return creator.Number == step.Number
                    ? $"Step {Number(step.Number)} reads '{path}', which it creates itself; list only files that exist before the step."
                    : creator.Number > step.Number
                    ? $"Step {Number(step.Number)} reads '{path}' before step {Number(creator.Number)} creates it."
                    : $"Step {Number(step.Number)} reads '{path}', created by step {Number(creator.Number)}, but doesn't depend on step {Number(creator.Number)}.";
            }
        }
    }

    /// <summary>
    /// Two steps that change one file must depend on each other. Left out: a file one of them creates, which the plan's order
    /// rule already reports, and steps Tevrin adds to a valid plan, which the clash rule (§4.137) keeps apart when they run.
    /// </summary>
    private static IEnumerable<string> SameFileReasons(IReadOnlyList<PlanStep> steps, Dictionary<int, HashSet<int>> earlier)
    {
        var own = steps.Where(s => s.AddedBy != PlanStep.AddedByTevrin).ToList();
        for (var i = 0; i < own.Count; i++)
        {
            for (var j = i + 1; j < own.Count; j++)
            {
                var (first, second) = (own[i], own[j]);
                if (earlier[second.Number].Contains(first.Number) || earlier[first.Number].Contains(second.Number))
                {
                    continue;
                }

                foreach (var file in first.Files)
                {
                    if (second.Files.FirstOrDefault(f => SamePath(f.Path, file.Path)) is { } other && !IsReportedByOrder(file, other))
                    {
                        yield return $"Steps {Number(first.Number)} and {Number(second.Number)} both change '{file.Path}'; make step {Number(second.Number)} depend on step {Number(first.Number)}.";
                    }
                }
            }
        }
    }

    private static bool IsReportedByOrder(DeclaredFile a, DeclaredFile b) =>
        a.Path == b.Path && (a.Action == FileAction.Create || b.Action == FileAction.Create);

    private static bool SamePath(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

    private static IReadOnlyList<string>? Trimmed(IReadOnlyList<string>? values) =>
        values is null ? null : [.. values.Select(v => v.Trim()).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);
}

/// <summary>The steps each step depends on, directly or through others.</summary>
internal static class PlanDependencies
{
    /// <summary>Built in order; a dependency on a later step (an invalid plan) is left out.</summary>
    public static Dictionary<int, HashSet<int>> Closure(IReadOnlyList<PlanStep> steps)
    {
        var closure = new Dictionary<int, HashSet<int>>();
        foreach (var step in steps)
        {
            var all = new HashSet<int>();
            foreach (var dependency in step.Dependencies.Where(d => d >= 1 && d < step.Number))
            {
                all.Add(dependency);
                if (closure.TryGetValue(dependency, out var inherited))
                {
                    all.UnionWith(inherited);
                }
            }

            closure.TryAdd(step.Number, all);
        }

        return closure;
    }
}
