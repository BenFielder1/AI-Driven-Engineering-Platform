namespace Tevrin.Packs.Careers;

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
