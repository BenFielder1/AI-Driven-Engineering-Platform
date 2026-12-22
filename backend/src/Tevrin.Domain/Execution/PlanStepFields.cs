using System.Globalization;

namespace Tevrin.Domain.Execution;

/// <summary>
/// FR-635: what a new plan's <c>sections</c> and <c>read</c> are checked against. <c>null</c> means unknown, and then existence
/// isn't checked. Set it (<see cref="PlanAgents.References"/>) when an implementation plan is generated or edited; leave it out
/// when a stored plan is read, so a plan that was accepted once stays valid.
/// </summary>
public sealed record PlanReferences(SpecificationIndex? Specification, IReadOnlySet<string>? RepoFiles);

/// <summary>
/// FR-635: the rules of the plan fields for small steps (<see cref="PlanStep.Sections"/>, <see cref="PlanStep.Read"/>,
/// <see cref="PlanStep.Shared"/>). They apply when <see cref="PlanAgents.References"/> is set and at least one step has one of
/// the fields, even an empty one. A plan with none of them is an older plan: it stays valid and runs one step at a time.
/// </summary>
public static class PlanStepFields
{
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

    /// <summary>Why normalised steps break the rules, or nothing when the rules don't apply.</summary>
    internal static IEnumerable<string> Reasons(IReadOnlyList<PlanStep> steps, PlanReferences? references)
    {
        if (references is null || !AreUsed(steps))
        {
            return [];
        }

        var earlier = PlanDependencies.Closure(steps);
        return
        [
            .. steps.SelectMany(s => StepReasons(s, steps, earlier, references)),
            .. SameFileReasons(steps, earlier),
        ];
    }

    private static IEnumerable<string> StepReasons(
        PlanStep step, IReadOnlyList<PlanStep> steps, Dictionary<int, HashSet<int>> earlier, PlanReferences references)
    {
        // A specification without requirement IDs has nothing to cover, and a step Tevrin added implements no requirement.
        if (step.Covers.Count == 0 && step.AddedBy != PlanStep.AddedByTevrin && references.Specification is not { Requirements.Count: 0 })
        {
            yield return $"Step {Number(step.Number)} has no \"covers\"; name the requirements (FR-n) it implements.";
        }

        foreach (var section in step.Sections ?? [])
        {
            if (references.Specification is { } specification && specification.FindHeadings(section).Count == 0)
            {
                yield return $"Step {Number(step.Number)} names the section '{CodeGeneration.OneLine(section)}', which is not a heading of the specification.";
            }
        }

        foreach (var path in step.Read ?? [])
        {
            if (references.RepoFiles?.Contains(path, StringComparer.OrdinalIgnoreCase) == true)
            {
                continue;
            }

            var creator = steps.FirstOrDefault(s => s.Files.Any(f => f.Action == FileAction.Create && SamePath(f.Path, path)));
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
