using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Xml.Linq;
using Tevrin.Auth.Configuration;

namespace Tevrin.UnitTests.Architecture;

/// <summary>
/// FR-468, FR-477, FR-502 (the auth host's part), SPEC §9.2: <c>Tevrin.Auth</c> doesn't reference <c>Tevrin.Api</c>, any
/// <c>Tevrin.Engine.*</c> or <c>Tevrin.Pack.*</c> assembly; it uses only the <c>Persistence</c> and <c>Security</c>
/// namespaces of <c>Tevrin.Infrastructure</c>; it never uses <c>api</c>'s key ring or secret protector (FR-534: its own ring
/// and cookie are allowed); and <c>Tevrin.Api</c> maps no
/// <c>/connect</c> or <c>/.well-known</c> route. Checks the compiled references, the type references in the IL and the project files.
/// </summary>
public partial class AuthDependencyTests
{
    private static readonly string AuthAssemblyPath = typeof(AuthServerOptions).Assembly.Location;

    private static readonly string[] AllowedInfrastructureNamespaces = ["Tevrin.Infrastructure.Persistence", "Tevrin.Infrastructure.Security"];

    [Fact]
    public void FR502_auth_references_no_api_engine_or_pack_assembly()
    {
        var offending = typeof(AuthServerOptions).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .Where(name => name.Equals("Tevrin.Api", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Tevrin.Engine.", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Tevrin.Pack.", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("Tevrin.Packs.", StringComparison.OrdinalIgnoreCase))
            .ToList();

        Assert.Empty(offending);
    }

    [Fact]
    public void FR502_auth_project_references_only_hosting_and_platform()
    {
        // SPEC §9.2: AUTH → HOSTING & PLAT; Tevrin.Infrastructure comes through Tevrin.Platform.
        var project = XDocument.Load(Path.Combine(SourceRoot(), "Tevrin.Auth", "Tevrin.Auth.csproj"));

        Assert.Equal(
            ["Tevrin.Hosting", "Tevrin.Platform"],
            project.Descendants("ProjectReference")
                .Select(e => Path.GetFileNameWithoutExtension(((string?)e.Attribute("Include") ?? string.Empty).Replace((char)92, '/')))
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FR502_auth_uses_only_the_persistence_and_security_namespaces_of_infrastructure()
    {
        var offending = TypeReferences("Tevrin.Infrastructure")
            .Where(ns => !AllowedInfrastructureNamespaces.Any(allowed => ns == allowed || ns.StartsWith(allowed + ".", StringComparison.Ordinal)))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.Empty(offending);
    }

    [Fact]
    public void FR477_FR534_auth_never_uses_the_api_key_ring_or_the_secret_protector()
    {
        // FR-534 amends FR-477: auth has its own Data Protection key ring (tevrin-auth, in auth_data_protection_keys) for
        // its tevrin.idp cookie and antiforgery, but never api's ring (files on api's volume) or what it protects.
        var offending = AllTypeReferences()
            .Where(t => t.Name is "ISecretProtector" or "ISecretProtectors" or "DataProtectionSetup"
                || (t.Assembly == "Tevrin.Infrastructure" && t.Namespace.StartsWith("Tevrin.Infrastructure.Security", StringComparison.Ordinal)
                    && t.Name.Contains("Protect", StringComparison.Ordinal)))
            .Select(t => $"{t.Namespace}.{t.Name}")
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.Empty(offending);
    }

    [Fact]
    public void FR534_auth_persists_its_keys_only_in_the_database_never_on_the_file_system()
    {
        // PersistKeysToFileSystem and the file repository would put auth's keys somewhere api's could be (D-1.0.0-75).
        var offending = AllTypeReferences()
            .Where(t => t.Name is "FileSystemXmlRepository" or "RegistryXmlRepository")
            .Select(t => $"{t.Namespace}.{t.Name}")
            .ToList();

        Assert.Empty(offending);
        Assert.Contains(AllTypeReferences(), t => t.Name == "IXmlRepository");
    }

    [Fact]
    public void FR502_api_maps_no_connect_route()
    {
        var offending = Directory.EnumerateFiles(Path.Combine(SourceRoot(), "Tevrin.Api"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => AuthRoute().IsMatch(File.ReadAllText(path)))
            .ToList();

        Assert.Empty(offending);
    }

    /// <summary>A route literal of the auth host: <c>"/connect/…"</c> or <c>"/.well-known/…"</c> (the API's own
    /// <c>/api/github/connect</c> group route has no further segment).</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"""/?(connect|\.well-known)/")]
    private static partial System.Text.RegularExpressions.Regex AuthRoute();

    /// <summary>The namespaces of the types <c>Tevrin.Auth</c>'s IL references from <paramref name="assemblyName"/>.</summary>
    private static IEnumerable<string> TypeReferences(string assemblyName) =>
        AllTypeReferences().Where(t => t.Assembly == assemblyName).Select(t => t.Namespace);

    private static List<(string Assembly, string Namespace, string Name)> AllTypeReferences()
    {
        using var stream = File.OpenRead(AuthAssemblyPath);
        using var pe = new PEReader(stream);
        var reader = pe.GetMetadataReader();
        var result = new List<(string, string, string)>();
        foreach (var handle in reader.TypeReferences)
        {
            var type = reader.GetTypeReference(handle);
            var scope = type.ResolutionScope;
            while (scope.Kind == HandleKind.TypeReference)
            {
                scope = reader.GetTypeReference((TypeReferenceHandle)scope).ResolutionScope;
            }

            var assembly = scope.Kind == HandleKind.AssemblyReference
                ? reader.GetString(reader.GetAssemblyReference((AssemblyReferenceHandle)scope).Name)
                : string.Empty;
            var ns = type.Namespace.IsNil ? OuterNamespace(reader, type) : reader.GetString(type.Namespace);
            result.Add((assembly, ns, reader.GetString(type.Name)));
        }

        return result;
    }

    /// <summary>The namespace of a nested type's outermost declaring type.</summary>
    private static string OuterNamespace(MetadataReader reader, TypeReference type)
    {
        while (type.ResolutionScope.Kind == HandleKind.TypeReference)
        {
            type = reader.GetTypeReference((TypeReferenceHandle)type.ResolutionScope);
        }

        return reader.GetString(type.Namespace);
    }

    /// <summary><c>backend/src</c>, found by walking up from the test binaries.</summary>
    private static string SourceRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Tevrin.Auth", "Tevrin.Auth.csproj")))
            {
                return Path.Combine(dir.FullName, "src");
            }
        }

        throw new InvalidOperationException($"backend/src not found above {AppContext.BaseDirectory}.");
    }
}
