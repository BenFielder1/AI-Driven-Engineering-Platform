using Tevrin.Packs.Hosting;

namespace Tevrin.Engine.Tests.Architecture;

/// <summary>
/// FR-433 (1.0.0), SPEC §9.2: <c>Tevrin.Packs.Hosting</c> is a host-side composition project. It references the five
/// official packs and the engine (runtime and domain), never a product project, the SDLC pack or the engine's API; no
/// pack or engine project references it. The packs load their embedded files through <c>EmbeddedPack</c>, not their own
/// resource code.
/// </summary>
public partial class EngineDependencyTests
{
    private const string PacksHostingProject = "Tevrin.Packs.Hosting";

    /// <summary>What the packs host may reference among our assemblies.</summary>
    private static readonly string[] PacksHostingAllowed =
    [
        "Tevrin.Engine.Domain",
        "Tevrin.Engine.Runtime",
        "Tevrin.Pack.Coach",
        "Tevrin.Pack.Careers",
        "Tevrin.Pack.Studio",
        "Tevrin.Pack.Forecasting",
        "Tevrin.Pack.Markets",
    ];

    [Fact]
    public void FR433_the_packs_host_references_only_the_official_packs_and_the_engine()
    {
        var offending = References(PacksHostingProject, typeof(OfficialPacks).Assembly)
            .Where(r => (r.StartsWith("Tevrin", StringComparison.OrdinalIgnoreCase) || r.StartsWith("Aide", StringComparison.OrdinalIgnoreCase) || r.Equals("tevrin", StringComparison.Ordinal))
                && !PacksHostingAllowed.Contains(r, StringComparer.Ordinal))
            .ToList();

        Assert.Empty(offending);
        Assert.Equal(
            PacksHostingAllowed.Where(p => p != "Tevrin.Engine.Domain").Select(p => "project:" + p).Order(StringComparer.Ordinal),
            ProjectItems(PacksHostingProject).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FR433_no_pack_or_engine_project_references_the_packs_host()
    {
        var offending = EngineProjects.Concat(PackProjects)
            .Where(p => References(p.Project, p.Assembly).Contains(PacksHostingProject, StringComparer.OrdinalIgnoreCase))
            .Select(p => p.Project)
            .ToList();

        Assert.Empty(offending);
    }

    [Fact]
    public void FR433_no_official_pack_reads_its_manifest_resources_itself()
    {
        // EmbeddedPack (Tevrin.Engine.Domain) is the one loader; the SDLC pack keeps its own (it isn't an official pack here).
        var offending = PackProjects
            .Where(p => p.Project != "Tevrin.Pack.Sdlc")
            .SelectMany(p => SourceFiles(p.Project))
            .Where(path => File.ReadAllText(path).Contains("GetManifestResourceStream", StringComparison.Ordinal))
            .Select(Path.GetFileName)
            .ToList();

        Assert.Empty(offending);
    }
}
