using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Pack.Careers;

/// <summary>§5.1: <c>candidate_contact</c>.</summary>
public sealed record CandidateContact(string? Name, string? Email, string? Phone, string? Location, IReadOnlyList<string> Links)
{
    public static CandidateContact Read(string? json)
    {
        using var document = CareersJson.Parse(json, CareersArtifacts.CandidateContact);
        var root = document.RootElement;
        return new CandidateContact(
            CareersJson.Str(root, "name")?.Trim(),
            CareersJson.Str(root, "email")?.Trim(),
            CareersJson.Str(root, "phone")?.Trim(),
            CareersJson.Str(root, "location")?.Trim(),
            [.. CareersJson.Strings(root, "links").Select(l => l.Trim()).Where(l => l.Length > 0)]);
    }
}

/// <summary>
/// FR-381, §4.80: the master CV and contact checks before any agent runs, pure.
/// <list type="bullet">
/// <item>M1: every master CV item has an id matching <see cref="IdPattern"/>, unique across the CV: one finding per
/// duplicated id (<c>M1: id "acme-a1" is used 2 times</c>, in first-use order), then one per missing or malformed id.</item>
/// <item>M2: <c>candidate_contact</c> has a name. M3: it has an email or a phone.</item>
/// </list>
/// </summary>
public static partial class MasterCvRules
{
    /// <summary>§4.80: a master CV id.</summary>
    public const string IdPattern = "^[a-z][a-z0-9-]{0,39}$";

    [GeneratedRegex(IdPattern, RegexOptions.CultureInvariant)]
    private static partial Regex Id();

    public static IReadOnlyList<string> Check(MasterCv masterCv, CandidateContact contact)
    {
        ArgumentNullException.ThrowIfNull(masterCv);
        ArgumentNullException.ThrowIfNull(contact);
        var findings = new List<string>();
        findings.AddRange(masterCv.Ids
            .Where(i => i.Id is not null)
            .GroupBy(i => i.Id!, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => $"M1: id \"{g.Key}\" is used {g.Count()} times"));
        foreach (var (path, id) in masterCv.Ids)
        {
            if (id is null)
            {
                findings.Add($"M1: {path} has no id");
            }
            else if (!Id().IsMatch(id))
            {
                findings.Add($"M1: {path} id \"{id}\" doesn't match {IdPattern}");
            }
        }

        if (string.IsNullOrEmpty(contact.Name))
        {
            findings.Add("M2: the contact details have no name");
        }

        if (string.IsNullOrEmpty(contact.Email) && string.IsNullOrEmpty(contact.Phone))
        {
            findings.Add("M3: the contact details have no email or phone");
        }

        return findings;
    }
}

/// <summary>FR-381: <c>careers.master-cv-valid</c>, the engine adapter of <see cref="MasterCvRules"/> (a requires-guard on
/// <c>scout</c>): it reads the run's pinned <c>master_cv</c> and <c>candidate_contact</c>. An unmet check fails the stage
/// with its reasons before the job scout runs.</summary>
public sealed class MasterCvValidGuard(ICareersInputsSource inputs) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var masterCv = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.MasterCv, cancellationToken).ConfigureAwait(false);
        var contact = await inputs.ReadArtifactAsync(context.RunId, CareersArtifacts.CandidateContact, cancellationToken).ConfigureAwait(false);
        if (masterCv is null || contact is null)
        {
            return GuardResult.Fail($"careers.master-cv-valid: the run has no {(masterCv is null ? CareersArtifacts.MasterCv : CareersArtifacts.CandidateContact)}.");
        }

        try
        {
            var findings = MasterCvRules.Check(MasterCv.Read(masterCv), CandidateContact.Read(contact));
            return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("careers.master-cv-valid: " + e.Message);
        }
    }
}
