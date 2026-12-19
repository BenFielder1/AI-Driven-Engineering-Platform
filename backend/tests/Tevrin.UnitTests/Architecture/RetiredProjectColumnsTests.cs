using System.Text.RegularExpressions;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.UnitTests.Architecture;

/// <summary>
/// FR-614, FR-617: a Build project's lifecycle state lives only on its pipeline run. The <c>Project</c> entity has no
/// lifecycle property, no source outside the migrations and the project configuration names the retired <c>projects</c>
/// columns, and the dual-write interceptor is gone.
/// </summary>
public sealed partial class RetiredProjectColumnsTests
{
    private static readonly string[] Retired = ["CurrentPhase", "Status", "Checkpoint", "ApprovalMode", "ReviewCycle", "ExtraReviewCycles"];

    [Fact]
    public void FR614_Project_has_no_lifecycle_state_property()
    {
        var properties = typeof(Project).GetProperties().Select(p => p.Name).ToHashSet(StringComparer.Ordinal);

        Assert.All(Retired, name => Assert.DoesNotContain(name, properties));
    }

    [Fact]
    public void FR614_the_dual_write_interceptor_does_not_exist()
    {
        var types = typeof(TevrinDbContext).Assembly.GetTypes().Select(t => t.Name);

        Assert.DoesNotContain("PipelineRunSyncInterceptor", types);
        Assert.DoesNotContain("PipelineRunBackfill", types);
    }

    /// <summary>Code, not comments: a doc comment may describe the retired columns.</summary>
    [Fact]
    public void FR614_no_source_outside_the_migrations_and_the_project_configuration_names_a_retired_column()
    {
        var src = Path.Combine(RepoRoot(), "backend", "src");
        var offenders = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !IsExcluded(Path.GetRelativePath(src, f)))
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (File: Path.GetRelativePath(src, f), Line: i + 1, Text: line)))
            .Where(l => !l.Text.TrimStart().StartsWith("//", StringComparison.Ordinal) && RetiredReference().IsMatch(l.Text))
            .Select(l => $"{l.File}:{l.Line}: {l.Text.Trim()}")
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void FR614_the_retired_column_guard_finds_a_reference()
    {
        Assert.Matches(RetiredReference(), "SELECT current_phase FROM projects");
        Assert.Matches(RetiredReference(), "builder.Property<int?>(RetiredBuildColumns.Checkpoint);");
        Assert.DoesNotMatch(RetiredReference(), "r.CurrentStage == wanted");
    }

    private static bool IsExcluded(string relative)
    {
        var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return parts.Contains("Migrations") || parts.Contains("bin") || parts.Contains("obj")
            || parts[^1] == "ProjectConfigurations.cs";
    }

    /// <summary>The retired column names as SQL (<c>current_phase</c>) or as the shadow properties' holder.</summary>
    [GeneratedRegex(@"\bcurrent_phase\b|\bRetiredBuildColumns\b|\bprojects\.(status|checkpoint|review_cycle|extra_review_cycles)\b")]
    private static partial Regex RetiredReference();

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "backend", "Tevrin.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("The repository root wasn't found.");
    }
}
