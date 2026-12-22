using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Tevrin.Infrastructure.Git;

/// <summary>
/// Where Git working copies live (§5, §9): <c>Workspaces:Root</c> if set; otherwise <c>/data/workspaces</c> in a
/// container (the <c>tevrin-data</c> volume), or <c>%LOCALAPPDATA%/aide/workspaces</c> for the dev loop.
/// A project's working copy is <c>{root}/{projectId}</c>, and its steps' checkouts (FR-630) are under
/// <c>{root}/.steps/{projectId}</c>.
/// </summary>
public interface IWorkspaceStore
{
    string Root { get; }

    string PathFor(Guid projectId);

    /// <summary>Deletes a project's working copy and its steps' checkouts, if there are any. Best-effort: failures are logged, never thrown.</summary>
    bool TryDelete(Guid projectId);
}

internal sealed partial class WorkspaceStore(IConfiguration configuration, ILogger<WorkspaceStore> logger) : IWorkspaceStore
{
    public const string RootKey = "Workspaces:Root";
    public const string ContainerRoot = "/data/workspaces";

    public string Root { get; } = ResolveRoot(configuration);

    public static string ResolveRoot(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (configuration[RootKey] is { Length: > 0 } configured)
        {
            return Path.GetFullPath(configured);
        }

        if (string.Equals(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"), "true", StringComparison.OrdinalIgnoreCase))
        {
            return ContainerRoot;
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "aide", "workspaces");
    }

    public string PathFor(Guid projectId) => Path.Combine(Root, projectId.ToString("D"));

    /// <summary>The folder of every project's step checkouts (FR-630), beside the working copies.</summary>
    public static string StepsRoot(string root) => Path.Combine(root, ".steps");

    public static string StepsPathFor(string root, Guid projectId) => Path.Combine(StepsRoot(root), projectId.ToString("N"));

    /// <summary>Deletes a directory if it exists. Git marks object files read-only, which blocks deletion on Windows.</summary>
    public static void DeleteDirectory(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }

        foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
        {
            File.SetAttributes(file, FileAttributes.Normal);
        }

        Directory.Delete(path, recursive: true);
    }

    public bool TryDelete(Guid projectId)
    {
        var path = PathFor(projectId);
        try
        {
            DeleteDirectory(StepsPathFor(Root, projectId));
            if (!Directory.Exists(path))
            {
                return true;
            }

            DeleteDirectory(path);
            LogDeleted(logger, projectId);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogDeleteFailed(logger, ex, projectId);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Deleted the working copy of project {ProjectId}")]
    private static partial void LogDeleted(ILogger logger, Guid projectId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not delete the working copy of project {ProjectId}; remove it manually")]
    private static partial void LogDeleteFailed(ILogger logger, Exception exception, Guid projectId);
}

