using System.Xml.Linq;
using Tevrin.Hosting;

namespace Tevrin.UnitTests.Architecture;

/// <summary>
/// FR-431, SPEC §9.2: <c>Tevrin.Hosting</c> is shared by every host, so it references no Tevrin project at all (no host,
/// product, engine or pack assembly): hosts reference it, never the other way round. Checks the compiled references and
/// the project file, so an unused reference fails too.
/// </summary>
public class HostingDependencyTests
{
    [Fact]
    public void FR431_hosting_assembly_references_no_tevrin_assembly()
    {
        var offending = typeof(TevrinHostingOptions).Assembly
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .Where(name => name.StartsWith("Tevrin", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Aide", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.Empty(offending);
    }

    [Fact]
    public void FR431_hosting_project_has_no_project_references()
    {
        var project = XDocument.Load(Path.Combine(SourceRoot(), "Tevrin.Hosting", "Tevrin.Hosting.csproj"));

        Assert.Empty(project.Descendants("ProjectReference"));
    }

    /// <summary><c>backend/src</c>, found by walking up from the test binaries.</summary>
    private static string SourceRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "src", "Tevrin.Hosting", "Tevrin.Hosting.csproj");
            if (File.Exists(candidate))
            {
                return Path.Combine(dir.FullName, "src");
            }
        }

        throw new InvalidOperationException($"backend/src not found above {AppContext.BaseDirectory}.");
    }
}
