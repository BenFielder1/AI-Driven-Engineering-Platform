using System.Reflection;
using System.Xml.Linq;
using Tevrin.Platform;
using Tevrin.Platform.Domain;

namespace Tevrin.UnitTests.Architecture;

/// <summary>
/// SPEC §9.2 (1.0.0): <c>Tevrin.Platform.Domain</c> is pure (no EF Core, ASP.NET Core or Npgsql) and of ours references
/// only <c>Tevrin.Engine.Domain</c> (PLATD → ED); <c>Tevrin.Platform</c> references only <c>Tevrin.Platform.Domain</c>,
/// <c>Tevrin.Engine.Runtime</c> and <c>Tevrin.Infrastructure</c> (PLAT → PLATD &amp; ERT &amp; INF). Each rule checks the
/// compiled references and the project file, so an unused reference fails too.
/// </summary>
public class PlatformDependencyTests
{
    [Fact]
    public void Section_9_2_platform_domain_references_no_ef_core_aspnet_core_or_npgsql()
    {
        string[] forbidden = ["Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore", "Npgsql"];

        var offending = References("Tevrin.Platform.Domain", typeof(PlatformDomainAssembly).Assembly)
            .Where(name => forbidden.Any(prefix => name.StartsWith(prefix, StringComparison.Ordinal)))
            .ToList();

        Assert.Empty(offending);
    }

    [Fact]
    public void Section_9_2_platform_domain_references_only_the_engine_domain_of_ours()
    {
        var offending = References("Tevrin.Platform.Domain", typeof(PlatformDomainAssembly).Assembly)
            .Where(IsOurs)
            .Where(name => name != "Tevrin.Engine.Domain")
            .ToList();

        Assert.Empty(offending);
        Assert.Equal(["project:Tevrin.Engine.Domain"], ProjectItems("Tevrin.Platform.Domain"));
    }

    [Fact]
    public void Section_9_2_platform_references_only_platform_domain_engine_runtime_and_infrastructure()
    {
        string[] allowed = ["Tevrin.Platform.Domain", "Tevrin.Engine.Runtime", "Tevrin.Infrastructure"];

        // Transitive ones the compiler may record for types the code uses (entities, Result, the store's context).
        string[] transitive = ["Tevrin.Domain", "Tevrin.Engine.Domain"];

        var offending = References("Tevrin.Platform", typeof(PlatformAssembly).Assembly)
            .Where(IsOurs)
            .Where(name => !allowed.Contains(name, StringComparer.Ordinal) && !transitive.Contains(name, StringComparer.Ordinal))
            .ToList();

        Assert.Empty(offending);
        Assert.Equal(
            allowed.Select(name => "project:" + name).Order(StringComparer.Ordinal),
            ProjectItems("Tevrin.Platform").Order(StringComparer.Ordinal));
    }

    private static bool IsOurs(string reference) =>
        reference.StartsWith("Tevrin.", StringComparison.OrdinalIgnoreCase) || reference.Equals("tevrin", StringComparison.OrdinalIgnoreCase);

    /// <summary>The compiled assembly references plus the project file's references (by name).</summary>
    private static IEnumerable<string> References(string project, Assembly assembly) =>
        assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .Concat(ProjectItems(project).Select(item => item[(item.IndexOf(':', StringComparison.Ordinal) + 1)..]))
            .Distinct(StringComparer.Ordinal);

    /// <summary>The project file's references as <c>project:Name</c>, <c>package:Id</c> and <c>framework:Name</c>.</summary>
    private static List<string> ProjectItems(string project)
    {
        var doc = XDocument.Load(Path.Combine(SourceRoot(), project, project + ".csproj"));
        return
        [
            .. doc.Descendants("ProjectReference")
                .Select(e => "project:" + Path.GetFileNameWithoutExtension(((string?)e.Attribute("Include") ?? string.Empty).Replace((char)92, '/'))),
            .. doc.Descendants("PackageReference").Select(e => "package:" + (string?)e.Attribute("Include")),
            .. doc.Descendants("FrameworkReference").Select(e => "framework:" + (string?)e.Attribute("Include")),
        ];
    }

    /// <summary><c>backend/src</c>, found by walking up from the test binaries.</summary>
    private static string SourceRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Tevrin.Platform.Domain", "Tevrin.Platform.Domain.csproj")))
            {
                return Path.Combine(dir.FullName, "src");
            }
        }

        throw new InvalidOperationException($"backend/src not found above {AppContext.BaseDirectory}.");
    }
}
