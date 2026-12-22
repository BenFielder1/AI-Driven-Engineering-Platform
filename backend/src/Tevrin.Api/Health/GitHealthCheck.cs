using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Tevrin.Infrastructure.Git;

namespace Tevrin.Api.Health;

/// <summary>
/// FR-630, FR-637: ready only when git is installed and new enough to join a step to its branch
/// (<c>git merge-tree --write-tree</c>, 2.38). Asked once: a good answer is kept, a bad one is asked again.
/// </summary>
public sealed partial class GitHealthCheck(IGitCli git) : IHealthCheck
{
    private static readonly Version Minimum = new(2, 38);

    private volatile string? _accepted;

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (_accepted is null)
        {
            var answer = await git.GetVersionAsync(cancellationToken);
            if (Problem(answer) is { } problem)
            {
                return HealthCheckResult.Unhealthy(problem);
            }

            _accepted = answer!.Trim();
        }

        return HealthCheckResult.Healthy(_accepted);
    }

    /// <summary>Why the output of <c>git --version</c> isn't enough, or <c>null</c>.</summary>
    public static string? Problem(string? versionOutput)
    {
        if (string.IsNullOrWhiteSpace(versionOutput))
        {
            return $"git is not installed or doesn't answer; version {Minimum} or later is needed.";
        }

        var match = VersionNumber().Match(versionOutput);
        return match.Success && new Version(Part(match, 1), Part(match, 2)) >= Minimum
            ? null
            : $"'{versionOutput.Trim()}' is too old: git {Minimum} or later is needed.";
    }

    private static int Part(Match match, int group) => int.Parse(match.Groups[group].ValueSpan, NumberStyles.None, CultureInfo.InvariantCulture);

    [GeneratedRegex(@"\b(\d{1,5})\.(\d{1,5})", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex VersionNumber();
}
