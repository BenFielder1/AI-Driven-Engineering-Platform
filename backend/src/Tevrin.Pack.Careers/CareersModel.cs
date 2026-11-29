using System.Text.Json;

namespace Tevrin.Pack.Careers;

/// <summary>§4.80: what kind of master CV item an id names.</summary>
public enum MasterItemKind
{
    Summary = 0,
    Role = 1,
    Achievement = 2,
    Education = 3,
    Certification = 4,
    Project = 5,
    Skill = 6,
}

/// <summary>
/// §4.80: one master CV item, with the text a source quote shows and the texts its numbers come from (§4.80 "Numbers":
/// an achievement's text and metrics; a role's title, employer and dates; and so on). <see cref="Path"/> is its JSON path.
/// </summary>
public sealed record MasterItem(string Id, MasterItemKind Kind, string Path, string Quote, IReadOnlyList<string> NumberTexts)
{
    /// <summary>The role an achievement belongs to (<c>null</c> for other kinds).</summary>
    public string? RoleId { get; init; }

    /// <summary>An achievement's or project's skill tags.</summary>
    public IReadOnlyList<string> SkillTags { get; init; } = [];
}

/// <summary>§5.1: a master CV role.</summary>
public sealed record MasterRole(string Id, string Employer, string Title, string? Start, string? End, IReadOnlyList<string> AchievementIds);

/// <summary>§5.1: a master CV education entry.</summary>
public sealed record MasterEducation(string Id, string Institution, string Qualification, string? Start, string? End);

/// <summary>§5.1: a master CV certification.</summary>
public sealed record MasterCertification(string Id, string Name, string? Issuer, string? Date);

/// <summary>
/// §5.1, §4.80: the pinned <c>master_cv</c>, read for the traceability rules. <see cref="Ids"/> lists every item's id with
/// its path, in document order and including duplicates (for M1); <see cref="Items"/> holds each id's first item.
/// </summary>
public sealed class MasterCv
{
    private MasterCv(
        string name,
        IReadOnlyList<(string Path, string? Id)> ids,
        IReadOnlyDictionary<string, MasterItem> items,
        IReadOnlyList<MasterRole> roles,
        IReadOnlyList<MasterEducation> education,
        IReadOnlyList<MasterCertification> certifications)
    {
        Name = name;
        Ids = ids;
        Items = items;
        Roles = roles;
        Education = education;
        Certifications = certifications;
    }

    public string Name { get; }

    public IReadOnlyList<(string Path, string? Id)> Ids { get; }

    public IReadOnlyDictionary<string, MasterItem> Items { get; }

    public IReadOnlyList<MasterRole> Roles { get; }

    public IReadOnlyList<MasterEducation> Education { get; }

    public IReadOnlyList<MasterCertification> Certifications { get; }

    public MasterRole? Role(string id) => Roles.FirstOrDefault(r => string.Equals(r.Id, id, StringComparison.Ordinal));

    public MasterItem? Item(string id) => Items.TryGetValue(id, out var item) ? item : null;

    /// <summary>The master skills' names.</summary>
    public IEnumerable<string> SkillNames => Items.Values.Where(i => i.Kind == MasterItemKind.Skill).Select(i => i.Quote);

    /// <summary>Reads <paramref name="json"/>; malformed content throws <see cref="FormatException"/>.</summary>
    public static MasterCv Read(string? json)
    {
        using var document = CareersJson.Parse(json, CareersArtifacts.MasterCv);
        var root = document.RootElement;
        var ids = new List<(string Path, string? Id)>();
        var items = new Dictionary<string, MasterItem>(StringComparer.Ordinal);
        var roles = new List<MasterRole>();
        var education = new List<MasterEducation>();
        var certifications = new List<MasterCertification>();

        void Add(MasterItem item)
        {
            ids.Add((item.Path, item.Id));
            items.TryAdd(item.Id, item);
        }

        void Item(string path, string? id, Func<string, MasterItem> make)
        {
            if (id is null)
            {
                ids.Add((path, null));
                return;
            }

            Add(make(id));
        }

        var summary = CareersJson.Arr(root, "summary");
        for (var i = 0; i < summary.Count; i++)
        {
            var text = CareersJson.Str(summary[i], "text") ?? string.Empty;
            Item($"summary[{i}]", CareersJson.Str(summary[i], "id"), id => new MasterItem(id, MasterItemKind.Summary, $"summary[{i}]", text, [text]));
        }

        var roleNodes = CareersJson.Arr(root, "roles");
        for (var i = 0; i < roleNodes.Count; i++)
        {
            var node = roleNodes[i];
            var roleId = CareersJson.Str(node, "id");
            var employer = CareersJson.Str(node, "employer") ?? string.Empty;
            var title = CareersJson.Str(node, "title") ?? string.Empty;
            var start = CareersJson.Str(node, "start");
            var end = CareersJson.Str(node, "end");
            var rolePath = $"roles[{i}]";
            Item(rolePath, roleId, id => new MasterItem(
                id, MasterItemKind.Role, rolePath, $"{title}, {employer}", [title, employer, start ?? string.Empty, end ?? string.Empty]));

            var achievementIds = new List<string>();
            var achievements = CareersJson.Arr(node, "achievements");
            for (var j = 0; j < achievements.Count; j++)
            {
                var a = achievements[j];
                var text = CareersJson.Str(a, "text") ?? string.Empty;
                var metrics = CareersJson.Arr(a, "metrics").Select(CareersJson.MetricText).OfType<string>().ToList();
                var path = $"{rolePath}.achievements[{j}]";
                var achievementId = CareersJson.Str(a, "id");
                if (achievementId is not null)
                {
                    achievementIds.Add(achievementId);
                }

                Item(path, achievementId, id => new MasterItem(id, MasterItemKind.Achievement, path, text, [text, .. metrics])
                {
                    RoleId = roleId,
                    SkillTags = CareersJson.Strings(a, "skills"),
                });
            }

            if (roleId is not null)
            {
                roles.Add(new MasterRole(roleId, employer, title, start, end, achievementIds));
            }
        }

        var educationNodes = CareersJson.Arr(root, "education");
        for (var i = 0; i < educationNodes.Count; i++)
        {
            var node = educationNodes[i];
            var institution = CareersJson.Str(node, "institution") ?? string.Empty;
            var qualification = CareersJson.Str(node, "qualification") ?? string.Empty;
            var start = CareersJson.Str(node, "start");
            var end = CareersJson.Str(node, "end");
            var path = $"education[{i}]";
            var id = CareersJson.Str(node, "id");
            Item(path, id, key => new MasterItem(
                key, MasterItemKind.Education, path, $"{qualification}, {institution}", [qualification, institution, start ?? string.Empty, end ?? string.Empty]));
            if (id is not null)
            {
                education.Add(new MasterEducation(id, institution, qualification, start, end));
            }
        }

        var certificationNodes = CareersJson.Arr(root, "certifications");
        for (var i = 0; i < certificationNodes.Count; i++)
        {
            var node = certificationNodes[i];
            var name = CareersJson.Str(node, "name") ?? string.Empty;
            var issuer = CareersJson.Str(node, "issuer");
            var date = CareersJson.Str(node, "date");
            var path = $"certifications[{i}]";
            var id = CareersJson.Str(node, "id");
            Item(path, id, key => new MasterItem(
                key, MasterItemKind.Certification, path, issuer is null ? name : $"{name}, {issuer}", [name, issuer ?? string.Empty, date ?? string.Empty]));
            if (id is not null)
            {
                certifications.Add(new MasterCertification(id, name, issuer, date));
            }
        }

        var projects = CareersJson.Arr(root, "projects");
        for (var i = 0; i < projects.Count; i++)
        {
            var node = projects[i];
            var name = CareersJson.Str(node, "name") ?? string.Empty;
            var description = CareersJson.Str(node, "description");
            var path = $"projects[{i}]";
            Item(path, CareersJson.Str(node, "id"), id => new MasterItem(
                id, MasterItemKind.Project, path, description is null ? name : $"{name}: {description}", [name, description ?? string.Empty])
            {
                SkillTags = CareersJson.Strings(node, "skills"),
            });
        }

        var skills = CareersJson.Arr(root, "skills");
        for (var i = 0; i < skills.Count; i++)
        {
            var node = skills[i];
            var name = CareersJson.Str(node, "name") ?? string.Empty;
            var years = CareersJson.Num(node, "years");
            var path = $"skills[{i}]";
            Item(path, CareersJson.Str(node, "id"), id => new MasterItem(
                id, MasterItemKind.Skill, path, name, [name, years is { } y ? CareersJson.Invariant(y) : string.Empty]));
        }

        var person = CareersJson.Obj(root, "person");
        var personName = person.ValueKind == JsonValueKind.Object ? CareersJson.Str(person, "name") ?? string.Empty : string.Empty;
        return new MasterCv(personName, ids, items, roles, education, certifications);
    }
}

/// <summary>§5.1: one job requirement (<c>must</c> weighs 3, <c>nice</c> 1).</summary>
public sealed record JobRequirement(string Id, string Text, bool Must);

/// <summary>§5.1: the scout's <c>job</c>, the fields the rules read.</summary>
public sealed record Job(string Company, string Title, IReadOnlyList<JobRequirement> Requirements, string? ApplyUrl)
{
    public static Job Read(string? json)
    {
        using var document = CareersJson.Parse(json, CareersArtifacts.Job);
        var root = document.RootElement;
        return new Job(
            CareersJson.Str(root, "company") ?? string.Empty,
            CareersJson.Str(root, "title") ?? string.Empty,
            [.. CareersJson.Arr(root, "requirements").Select(r => new JobRequirement(
                CareersJson.Str(r, "id") ?? string.Empty,
                CareersJson.Str(r, "text") ?? string.Empty,
                string.Equals(CareersJson.Str(r, "kind"), "must", StringComparison.Ordinal)))],
            CareersJson.Str(root, "applyUrl"));
    }
}

/// <summary>§4.79: how well the CV meets one requirement.</summary>
public enum MatchLevel
{
    Missing = 0,
    Partial = 1,
    Met = 2,
}

/// <summary>§5.1: one <c>fit_assessment.matches[i]</c>; <see cref="Level"/> is <c>null</c> for an unknown value.</summary>
public sealed record FitMatch(string RequirementId, MatchLevel? Level, IReadOnlyList<string> Evidence);

/// <summary>§5.1: a deal breaker the fit scorer says the job hits.</summary>
public sealed record DealBreakerHit(string Rule, string Reason);

/// <summary>§5.1: the fit scorer's <c>fit_assessment</c>, the fields the rules read.</summary>
public sealed record FitAssessment(IReadOnlyList<FitMatch> Matches, IReadOnlyList<DealBreakerHit> DealBreakersHit)
{
    public static FitAssessment Read(string? json)
    {
        using var document = CareersJson.Parse(json, CareersArtifacts.FitAssessment);
        var root = document.RootElement;
        return new FitAssessment(
            [.. CareersJson.Arr(root, "matches").Select(m => new FitMatch(
                CareersJson.Str(m, "requirementId") ?? string.Empty,
                CareersJson.Str(m, "match") switch
                {
                    "met" => MatchLevel.Met,
                    "partial" => MatchLevel.Partial,
                    "missing" => MatchLevel.Missing,
                    _ => null,
                },
                CareersJson.Strings(m, "evidence")))],
            ReadDealBreakers(root));
    }

    internal static IReadOnlyList<DealBreakerHit> ReadDealBreakers(JsonElement root) =>
        [.. CareersJson.Arr(root, "dealBreakersHit").Select(d => new DealBreakerHit(CareersJson.Str(d, "rule") ?? string.Empty, CareersJson.Str(d, "reason") ?? string.Empty))];
}

/// <summary>§5.1: <c>job_posting</c>.</summary>
public sealed record JobPosting(string? Url, string? Company, string? Title, bool AllowDuplicate, bool IgnoreFitThreshold)
{
    public static JobPosting Read(string? json)
    {
        using var document = CareersJson.Parse(json, CareersArtifacts.JobPosting);
        var root = document.RootElement;
        return new JobPosting(
            CareersJson.Str(root, "url"),
            CareersJson.Str(root, "company"),
            CareersJson.Str(root, "title"),
            CareersJson.Bool(root, "allowDuplicate"),
            CareersJson.Bool(root, "ignoreFitThreshold"));
    }
}

/// <summary>§5.1: <c>search_profile</c>, the fields the rules read (<c>minFitScore</c>, default 60).</summary>
public sealed record SearchProfile(decimal MinFitScore)
{
    public const decimal DefaultMinFitScore = 60;

    public static SearchProfile Default { get; } = new(DefaultMinFitScore);

    public static SearchProfile Read(string? json)
    {
        using var document = CareersJson.Parse(json, CareersArtifacts.SearchProfile);
        return new SearchProfile(CareersJson.Num(document.RootElement, "minFitScore") ?? DefaultMinFitScore);
    }
}
