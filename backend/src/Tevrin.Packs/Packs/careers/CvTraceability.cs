using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Careers;

/// <summary>§5.1: a tailored CV line (a summary sentence or a bullet) and its sources.</summary>
public sealed record CvLine(string Text, IReadOnlyList<string> Sources);

/// <summary>§5.1: <c>tailored_cv.experience[i]</c>.</summary>
public sealed record CvRole(string RoleId, string Employer, string Title, string? Start, string? End, IReadOnlyList<CvLine> Bullets);

/// <summary>§5.1: <c>tailored_cv.education[i]</c>.</summary>
public sealed record CvEducation(string Institution, string Qualification, string? Start, string? End, IReadOnlyList<string> Sources);

/// <summary>§5.1: <c>tailored_cv.certifications[i]</c>.</summary>
public sealed record CvCertification(string Name, string? Issuer, string? Date, IReadOnlyList<string> Sources);

/// <summary>§5.1: <c>tailored_cv.skills[i]</c>.</summary>
public sealed record CvSkill(string Name, IReadOnlyList<string> Sources);

/// <summary>§5.1: the CV tailor's <c>tailored_cv</c>.</summary>
public sealed record TailoredCv(
    string Headline,
    IReadOnlyList<CvLine> Summary,
    IReadOnlyList<CvRole> Experience,
    IReadOnlyList<CvEducation> Education,
    IReadOnlyList<CvCertification> Certifications,
    IReadOnlyList<CvSkill> Skills)
{
    public static TailoredCv Read(string? json)
    {
        using var document = CareersJson.Parse(json, CareersArtifacts.TailoredCv);
        var root = document.RootElement;
        return new TailoredCv(
            CareersJson.Str(root, "headline") ?? string.Empty,
            [.. CareersJson.Arr(root, "summary").Select(Line)],
            [.. CareersJson.Arr(root, "experience").Select(e => new CvRole(
                CareersJson.Str(e, "roleId") ?? string.Empty,
                CareersJson.Str(e, "employer") ?? string.Empty,
                CareersJson.Str(e, "title") ?? string.Empty,
                CareersJson.Str(e, "start"),
                CareersJson.Str(e, "end"),
                [.. CareersJson.Arr(e, "bullets").Select(Line)]))],
            [.. CareersJson.Arr(root, "education").Select(e => new CvEducation(
                CareersJson.Str(e, "institution") ?? string.Empty,
                CareersJson.Str(e, "qualification") ?? string.Empty,
                CareersJson.Str(e, "start"),
                CareersJson.Str(e, "end"),
                CareersJson.Strings(e, "sources")))],
            [.. CareersJson.Arr(root, "certifications").Select(c => new CvCertification(
                CareersJson.Str(c, "name") ?? string.Empty,
                CareersJson.Str(c, "issuer"),
                CareersJson.Str(c, "date"),
                CareersJson.Strings(c, "sources")))],
            [.. CareersJson.Arr(root, "skills").Select(s => new CvSkill(CareersJson.Str(s, "name") ?? string.Empty, CareersJson.Strings(s, "sources")))]);

        static CvLine Line(System.Text.Json.JsonElement e) => new(CareersJson.Str(e, "text") ?? string.Empty, CareersJson.Strings(e, "sources"));
    }
}

/// <summary>
/// FR-384, §4.80: the CV traceability rules T1–T7, pure. <see cref="Check"/> returns one finding per broken instance, as
/// <c>T&lt;n&gt;: message</c> with the JSON path, in rule order (T1–T7) and then document order; an empty list means the CV
/// passes.
/// <list type="bullet">
/// <item>T1: every summary sentence, bullet and skill has a source.</item>
/// <item>T2: every source (of every line, skill, education entry and certification) is a master CV id.</item>
/// <item>T3: each role's <c>roleId</c> is a master role, and its employer, title, start and end equal that role's (one
/// finding per field).</item>
/// <item>T4: a bullet's (existing) sources are achievements of its own role, or skills.</item>
/// <item>T5: every number in a summary sentence or bullet is among the numbers of its existing sources' texts and metrics
/// (<see cref="TextNumbers"/>). A line with no existing source is left to T1/T2. The headline cites nothing, so the
/// fact-checker checks it.</item>
/// <item>T6: each skill's name equals (case-insensitive, trimmed) a master skill name or a skill tag of a cited
/// achievement.</item>
/// <item>T7: each education entry and certification has a source of its kind, and equals it (institution, qualification
/// and dates; name, issuer and date).</item>
/// </list>
/// </summary>
public static class CvTraceabilityRules
{
    public static IReadOnlyList<string> Check(TailoredCv cv, MasterCv master)
    {
        ArgumentNullException.ThrowIfNull(cv);
        ArgumentNullException.ThrowIfNull(master);
        var t1 = new List<string>();
        var t2 = new List<string>();
        var t3 = new List<string>();
        var t4 = new List<string>();
        var t5 = new List<string>();
        var t6 = new List<string>();
        var t7 = new List<string>();

        void Sources(string path, IReadOnlyList<string> sources, bool needed)
        {
            if (needed && sources.Count == 0)
            {
                t1.Add($"T1: {path} has no sources");
            }

            t2.AddRange(sources.Where(s => master.Item(s) is null).Select(s => $"T2: {path} cites \"{s}\", which isn't in the master CV"));
        }

        void Numbers(string path, CvLine line)
        {
            var cited = line.Sources.Select(master.Item).OfType<MasterItem>().DistinctBy(i => i.Id).ToList();
            if (cited.Count == 0)
            {
                return;
            }

            var allowed = TextNumbers.Values(cited.SelectMany(i => i.NumberTexts));
            t5.AddRange(TextNumbers.Unsupported(line.Text, allowed).Select(n =>
                $"T5: {path} states \"{n.Raw}\", which isn't in its sources ({Quotes(cited)})"));
        }

        for (var i = 0; i < cv.Summary.Count; i++)
        {
            Sources($"summary[{i}]", cv.Summary[i].Sources, needed: true);
            Numbers($"summary[{i}]", cv.Summary[i]);
        }

        for (var i = 0; i < cv.Experience.Count; i++)
        {
            var role = cv.Experience[i];
            var path = $"experience[{i}]";
            var master0 = master.Role(role.RoleId);
            if (master0 is null)
            {
                t3.Add($"T3: {path}.roleId \"{role.RoleId}\" isn't a master CV role");
            }
            else
            {
                Same(t3, "T3", path + ".employer", role.Employer, master0.Employer, $"role {master0.Id}'s");
                Same(t3, "T3", path + ".title", role.Title, master0.Title, $"role {master0.Id}'s");
                Same(t3, "T3", path + ".start", role.Start, master0.Start, $"role {master0.Id}'s");
                Same(t3, "T3", path + ".end", role.End, master0.End, $"role {master0.Id}'s");
            }

            for (var j = 0; j < role.Bullets.Count; j++)
            {
                var bullet = role.Bullets[j];
                var bulletPath = $"{path}.bullets[{j}]";
                Sources(bulletPath, bullet.Sources, needed: true);
                if (master0 is not null)
                {
                    t4.AddRange(bullet.Sources
                        .Where(s => master.Item(s) is { } item
                            && item.Kind != MasterItemKind.Skill
                            && !(item.Kind == MasterItemKind.Achievement && string.Equals(item.RoleId, master0.Id, StringComparison.Ordinal)))
                        .Select(s => $"T4: {bulletPath} cites \"{s}\", which isn't an achievement of role {master0.Id} or a skill"));
                }

                Numbers(bulletPath, bullet);
            }
        }

        for (var i = 0; i < cv.Education.Count; i++)
        {
            var entry = cv.Education[i];
            var path = $"education[{i}]";
            Sources(path, entry.Sources, needed: false);
            var source = entry.Sources.Select(s => master.Education.FirstOrDefault(e => string.Equals(e.Id, s, StringComparison.Ordinal)))
                .OfType<MasterEducation>().FirstOrDefault();
            if (entry.Sources.Count == 0)
            {
                t7.Add($"T7: {path} has no sources");
            }
            else if (source is null)
            {
                t7.Add($"T7: {path} cites no master CV education entry");
            }
            else
            {
                Same(t7, "T7", path + ".institution", entry.Institution, source.Institution, source.Id + "'s");
                Same(t7, "T7", path + ".qualification", entry.Qualification, source.Qualification, source.Id + "'s");
                Same(t7, "T7", path + ".start", entry.Start, source.Start, source.Id + "'s");
                Same(t7, "T7", path + ".end", entry.End, source.End, source.Id + "'s");
            }
        }

        for (var i = 0; i < cv.Certifications.Count; i++)
        {
            var entry = cv.Certifications[i];
            var path = $"certifications[{i}]";
            Sources(path, entry.Sources, needed: false);
            var source = entry.Sources.Select(s => master.Certifications.FirstOrDefault(c => string.Equals(c.Id, s, StringComparison.Ordinal)))
                .OfType<MasterCertification>().FirstOrDefault();
            if (entry.Sources.Count == 0)
            {
                t7.Add($"T7: {path} has no sources");
            }
            else if (source is null)
            {
                t7.Add($"T7: {path} cites no master CV certification");
            }
            else
            {
                Same(t7, "T7", path + ".name", entry.Name, source.Name, source.Id + "'s");
                Same(t7, "T7", path + ".issuer", entry.Issuer, source.Issuer, source.Id + "'s");
                Same(t7, "T7", path + ".date", entry.Date, source.Date, source.Id + "'s");
            }
        }

        var skillNames = master.SkillNames.Select(Norm).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < cv.Skills.Count; i++)
        {
            var skill = cv.Skills[i];
            var path = $"skills[{i}]";
            Sources(path, skill.Sources, needed: true);
            var tags = skill.Sources.Select(master.Item).OfType<MasterItem>()
                .Where(item => item.Kind == MasterItemKind.Achievement)
                .SelectMany(item => item.SkillTags)
                .Select(Norm);
            if (!skillNames.Contains(Norm(skill.Name)) && !tags.Contains(Norm(skill.Name), StringComparer.OrdinalIgnoreCase))
            {
                t6.Add($"T6: {path} \"{skill.Name}\" isn't a master CV skill or a skill tag of a cited achievement");
            }
        }

        return [.. t1, .. t2, .. t3, .. t4, .. t5, .. t6, .. t7];
    }

    /// <summary>The cited sources' quotes, e.g. <c>acme-a2: "cut build time by 40%"</c>.</summary>
    internal static string Quotes(IEnumerable<MasterItem> cited) =>
        string.Join(", ", cited.Select(i => $"{i.Id}: \"{i.Quote}\""));

    private static void Same(List<string> findings, string rule, string path, string? actual, string? expected, string whose)
    {
        var a = actual?.Trim() ?? string.Empty;
        var e = expected?.Trim() ?? string.Empty;
        if (string.Equals(a, e, StringComparison.Ordinal))
        {
            return;
        }

        var stated = a.Length == 0 ? "is missing" : $"is \"{a}\"";
        var wanted = e.Length == 0 ? "has none" : $"is \"{e}\"";
        findings.Add($"{rule}: {path} {stated} but {whose} {wanted}");
    }

    private static string Norm(string name) => name.Trim();
}

/// <summary>FR-384: <c>careers.cv-traceability</c>, the engine adapter of <see cref="CvTraceabilityRules"/>: it validates
/// the CV tailor's <c>tailored_cv</c> (the stage output) against the run's pinned <c>master_cv</c>. It fails with one reason
/// per finding; then the fact-checker isn't called for the attempt (FR-377).</summary>
public sealed class CvTraceabilityGuard(ICareersInputsSource inputs) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Facts.Get<StageOutputFact>() is not { } output)
        {
            return GuardResult.Fail("careers.cv-traceability: there is no tailored_cv to check.");
        }

        var masterCv = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.MasterCv, cancellationToken).ConfigureAwait(false);
        if (masterCv is null)
        {
            return GuardResult.Fail("careers.cv-traceability: the run has no master_cv.");
        }

        try
        {
            var findings = CvTraceabilityRules.Check(TailoredCv.Read(output.Content), MasterCv.Read(masterCv));
            return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("careers.cv-traceability: " + e.Message);
        }
    }
}
