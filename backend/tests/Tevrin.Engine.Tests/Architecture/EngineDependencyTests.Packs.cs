using System.Reflection;
using System.Text.RegularExpressions;
using Tevrin.Packs;

namespace Tevrin.Engine.Tests.Architecture;

/// <summary>
/// FR-579–FR-582 (1.1.0), SPEC §9.1: the official packs are one project, <c>Tevrin.Packs</c>, with one folder per pack
/// (<c>Packs/&lt;pack id&gt;/</c>). No project has the old per-pack names any more; the rule that no pack references
/// another is checked by folder and namespace; no engine project references <c>Tevrin.Packs</c>; and <c>Tevrin.Packs</c>
/// references the engine only, never a product project (<c>Tevrin.{Api,Domain,Infrastructure}</c>,
/// <c>Tevrin.Platform*</c>, the hosts). The packs load their embedded files through the engine's <c>EmbeddedPack</c> and
/// <c>PackFolders</c>, not their own resource code.
/// </summary>
public partial class EngineDependencyTests
{
    private const string PacksProject = "Tevrin.Packs";

    private static readonly Assembly PacksAssembly = typeof(OfficialPacks).Assembly;

    /// <summary>What <c>Tevrin.Packs</c> may reference among our assemblies.</summary>
    private static readonly string[] PacksAllowed = ["Tevrin.Engine.Domain", "Tevrin.Engine.Runtime"];

    /// <summary>The backend folders that hold projects.</summary>
    private static readonly string[] ProjectFolders = ["src", "tests"];

    [Fact]
    public void FR582_no_project_is_named_Tevrin_Pack()
    {
        var backend = Path.GetDirectoryName(SourceRoot())!;
        var offending = ProjectFolders
            .SelectMany(folder => Directory.EnumerateFiles(Path.Combine(backend, folder), "*.csproj", SearchOption.AllDirectories))
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => name!.StartsWith(PackPrefix + ".", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.Empty(offending);
        Assert.DoesNotContain(PackPrefix + ".", File.ReadAllText(Path.Combine(backend, "Tevrin.slnx")), StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(Path.Combine(SourceRoot(), PacksProject, PacksProject + ".csproj")));
    }

    [Fact]
    public void FR582_the_packs_project_references_only_the_engine_never_a_product_project()
    {
        var offending = References(PacksProject, PacksAssembly)
            .Where(r => (r.StartsWith("Tevrin", StringComparison.OrdinalIgnoreCase) || r.StartsWith("Aide", StringComparison.OrdinalIgnoreCase))
                && !r.Equals(PacksProject, StringComparison.Ordinal)
                && !PacksAllowed.Contains(r, StringComparer.Ordinal))
            .ToList();

        Assert.Empty(offending);
        Assert.Equal(["project:Tevrin.Engine.Runtime"], ProjectItems(PacksProject));
    }

    [Fact]
    public void FR582_no_engine_project_references_the_packs_project()
    {
        var offending = EngineProjects
            .Where(p => References(p.Project, p.Assembly).Any(r => r.StartsWith(PackPrefix, StringComparison.OrdinalIgnoreCase)))
            .Select(p => p.Project)
            .ToList();

        Assert.Empty(offending);
    }

    [Fact]
    public void FR582_every_pack_folder_has_its_own_namespace()
    {
        // Packs/<id>/ holds Tevrin.Packs.<Id> (or a namespace under it), so the namespace check below sees every folder.
        var offending = PackFolderSources()
            .SelectMany(f => f.Files.Select(path => (f.Id, Path: path, Namespace: NamespaceOf(path))))
            .Where(f => f.Namespace is null || !IsFolderNamespace(f.Namespace, f.Id))
            .Select(f => $"{f.Id}: {Path.GetFileName(f.Path)} ({f.Namespace ?? "no namespace"})")
            .ToList();

        Assert.NotEmpty(PackFolderSources());
        Assert.Empty(offending);
    }

    [Fact]
    public void FR582_no_pack_folder_uses_another_packs_namespace()
    {
        // A sibling pack is reached by its full namespace (a using, or a qualified name) or, from inside Tevrin.Packs.*, by
        // its last segment ("Careers.CareersPack"). Comments don't count.
        var folders = PackFolderSources();
        var offending = folders
            .SelectMany(f => f.Files.SelectMany(path =>
            {
                var code = WithoutComments(File.ReadAllText(path));
                return folders
                    .Where(other => other.Id != f.Id)
                    .Select(other => FolderNamespace(other))
                    .Where(ns => code.Contains(ns, StringComparison.Ordinal)
                        || Regex.IsMatch(code, $@"(?<![\w.]){Regex.Escape(ns[(ns.LastIndexOf('.') + 1)..])}\.[A-Z]"))
                    .Select(ns => $"{f.Id}/{Path.GetFileName(path)} uses {ns}");
            }))
            .ToList();

        Assert.True(folders.Count >= 5, $"Expected the five official pack folders, found {folders.Count}.");
        Assert.Empty(offending);
    }

    [Fact]
    public void FR582_the_namespace_check_sees_a_sibling_pack()
    {
        // Guards the guard: both forms of reaching another pack are caught.
        Assert.Contains("Tevrin.Packs.Careers", WithoutComments("using Tevrin.Packs.Careers;"), StringComparison.Ordinal);
        Assert.Matches(@"(?<![\w.])Careers\.[A-Z]", WithoutComments("var x = Careers.CareersPack.PackId;"));
        Assert.DoesNotMatch(@"(?<![\w.])Careers\.[A-Z]", WithoutComments("/// see Careers.CareersPack"));
    }

    [Fact]
    public void FR579_no_pack_reads_its_manifest_resources_itself()
    {
        // EmbeddedPack and PackFolders (Tevrin.Engine.Domain) are the one loader.
        var offending = SourceFiles(PacksProject)
            .Where(path => File.ReadAllText(path) is var text
                && (text.Contains("GetManifestResourceStream", StringComparison.Ordinal) || text.Contains("GetManifestResourceNames", StringComparison.Ordinal)))
            .Select(Path.GetFileName)
            .ToList();

        Assert.Empty(offending);
    }

    /// <summary>Each folder of <c>Tevrin.Packs/Packs/</c> (its id) and its C# sources.</summary>
    private static List<(string Id, List<string> Files)> PackFolderSources()
    {
        var root = Path.Combine(SourceRoot(), PacksProject, "Packs");
        return
        [
            .. Directory.EnumerateDirectories(root)
                .Select(dir => (Id: Path.GetFileName(dir), Files: Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories).ToList()))
                .Where(f => f.Files.Count > 0)
                .OrderBy(f => f.Id, StringComparer.Ordinal),
        ];
    }

    /// <summary>A folder's namespace: <c>Tevrin.Packs.</c> and its id in Pascal case (<c>coach</c> → <c>Coach</c>,
    /// <c>job-board</c> → <c>JobBoard</c>).</summary>
    private static string FolderNamespace((string Id, List<string> Files) folder) =>
        "Tevrin.Packs." + string.Concat(folder.Id.Split('-').Select(part => char.ToUpperInvariant(part[0]) + part[1..]));

    private static bool IsFolderNamespace(string ns, string id)
    {
        var expected = FolderNamespace((id, []));
        return ns == expected || ns.StartsWith(expected + ".", StringComparison.Ordinal);
    }

    /// <summary>The file-scoped (or block) namespace a source declares, or <c>null</c>.</summary>
    private static string? NamespaceOf(string path) =>
        Regex.Match(File.ReadAllText(path), @"^namespace\s+([\w.]+)", RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>The source without <c>//</c> and <c>/* */</c> comments (good enough for namespace names: no pack source
    /// has a string literal containing <c>//</c> before a namespace).</summary>
    private static string WithoutComments(string source) =>
        Regex.Replace(Regex.Replace(source, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline), @"//[^\n]*", string.Empty);
}
