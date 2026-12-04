using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Projects;

/// <summary>FR-441 (1.0.0): where a new engine project's pack comes from.</summary>
public enum EngineProjectSource
{
    /// <summary>An empty user pack (FR-452), titled after the project.</summary>
    Blank = 0,

    /// <summary>One of the official packs, by its id (<c>packId</c>).</summary>
    Official = 1,

    /// <summary>A user pack from an uploaded zip (PR 3, FR-462).</summary>
    Import = 2,
}

/// <summary>FR-441, FR-444, §4.102 (1.0.0): engine project naming and creation rules.</summary>
public static class EngineProjectRules
{
    /// <summary>
    /// The longest project name (1.0.0 PR 2 decision): the limit of the SDLC wizard and of <c>PATCH /api/projects/{id}</c>,
    /// so every project's name can be edited and saved unchanged. The <c>projects.name</c> column allows 200.
    /// </summary>
    public const int NameMaxLength = 100;

    public const int DescriptionMaxLength = 2000;

    public const int PackIdMaxLength = 100;

    /// <summary>§4.102: the separator in a moved project's name, <c>"&lt;P's name&gt; · &lt;K's title&gt;"</c>.</summary>
    public const string MovedNameSeparator = " · ";

    /// <summary>
    /// FR-441: a new engine project needs a non-blank name (at most 100 characters), an optional description (at most
    /// 2,000) and a source. <see cref="EngineProjectSource.Official"/> needs a <c>packId</c>;
    /// <see cref="EngineProjectSource.Blank"/> (1.0.0 PR 3) and <see cref="EngineProjectSource.Import"/> (M90: an empty user
    /// pack the client then fills with <c>POST …/pack/import</c>, FR-462) need nothing more (a <c>packId</c> is ignored).
    /// </summary>
    public static Result ValidateNew(string? name, string? description, EngineProjectSource? source, string? packId)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(name))
        {
            problems.Add("name: A project name is required.");
        }
        else if (name.Trim().Length > NameMaxLength)
        {
            problems.Add($"name: Use at most {NameMaxLength} characters.");
        }

        if (description is not null && description.Trim().Length > DescriptionMaxLength)
        {
            problems.Add($"description: Use at most {DescriptionMaxLength} characters.");
        }

        switch (source)
        {
            case null:
                problems.Add("source.type: Choose where the project's pack comes from.");
                break;
            case EngineProjectSource.Official when string.IsNullOrWhiteSpace(packId):
                problems.Add("source.packId: Choose an official pack.");
                break;
            case EngineProjectSource.Official when packId!.Trim().Length > PackIdMaxLength:
                problems.Add($"source.packId: Use at most {PackIdMaxLength} characters.");
                break;
            case EngineProjectSource.Official or EngineProjectSource.Blank or EngineProjectSource.Import:
                break;
            default:
                problems.Add("source.type: Choose blank, official or import.");
                break;
        }

        return ProjectRules.ToResult(problems, "The engine project is invalid.");
    }

    /// <summary>
    /// §4.102: the name of the engine project a move creates, <c>"&lt;P's name&gt; · &lt;K's title&gt;"</c>. When that is
    /// longer than <see cref="NameMaxLength"/>, P's name is shortened (with an ellipsis) so the pack title stays whole.
    /// </summary>
    public static string MovedProjectName(string sourceName, string packTitle)
    {
        ArgumentNullException.ThrowIfNull(sourceName);
        ArgumentNullException.ThrowIfNull(packTitle);
        var suffix = MovedNameSeparator + packTitle.Trim();
        var source = sourceName.Trim();
        if (source.Length + suffix.Length <= NameMaxLength)
        {
            return source + suffix;
        }

        var room = NameMaxLength - suffix.Length - 1;
        return room <= 0
            ? (source + suffix)[..NameMaxLength]
            : source[..room].TrimEnd() + "…" + suffix;
    }
}
