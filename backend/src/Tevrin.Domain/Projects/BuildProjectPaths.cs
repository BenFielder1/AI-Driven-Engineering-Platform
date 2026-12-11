namespace Tevrin.Domain.Projects;

/// <summary>
/// FR-528, §4.124 (1.0.0): the web app's paths of build (SDLC) projects, which moved from <c>/projects…</c> to
/// <c>/build…</c>. Every link the API builds to a build project's page (notifications, emails, gate links, pull request
/// bodies, release notes) comes from here. The API routes (<c>/api/projects…</c>) are unchanged.
/// </summary>
public static class BuildProjectPaths
{
    /// <summary>The build projects list.</summary>
    public const string List = "/build";

    /// <summary>
    /// A build project's page: <c>/build/{id}</c>, or <c>/build/{id}/{subPath}</c> when <paramref name="subPath"/> is given
    /// (relative, already escaped, e.g. <c>release</c> or <c>artifacts/technical_specification</c>).
    /// </summary>
    public static string Project(Guid projectId, string? subPath = null) =>
        string.IsNullOrEmpty(subPath) ? $"{List}/{projectId:D}" : $"{List}/{projectId:D}/{subPath.TrimStart('/')}";
}
