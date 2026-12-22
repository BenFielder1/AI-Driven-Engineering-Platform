namespace Tevrin.Infrastructure.Git;

/// <summary>The disk the working copies and the steps' worktrees are on (§9.3).</summary>
public interface IWorkspaceDisk
{
    /// <summary>The bytes this process may still write there, or <c>null</c> when that can't be read.</summary>
    long? FreeBytes();
}

internal sealed class WorkspaceDisk(IWorkspaceStore workspaces) : IWorkspaceDisk
{
    public long? FreeBytes()
    {
        try
        {
            // The root is created with the first project; until then its nearest folder is on the same disk.
            var folder = new DirectoryInfo(Path.GetFullPath(workspaces.Root));
            while (!folder.Exists && folder.Parent is { } parent)
            {
                folder = parent;
            }

            return new DriveInfo(OperatingSystem.IsWindows() ? folder.Root.FullName : folder.FullName).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }
}
