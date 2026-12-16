using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Xml.Linq;
using Tevrin.ConsumerApi.Configuration;

namespace Tevrin.UnitTests.Architecture;

/// <summary>
/// FR-502 (the consumer API's part), SPEC §9.2: <c>Tevrin.ConsumerApi</c> doesn't reference <c>Tevrin.Api</c>; it uses only
/// the <c>Persistence</c> and <c>Security</c> namespaces of <c>Tevrin.Infrastructure</c>; it uses no Data Protection and no
/// cookies; its project references are exactly CON → HOSTING, PLAT, PACKS (<c>Tevrin.Packs</c>, FR-579) and ENGINE.API; and <c>Tevrin.Api</c> maps no
/// <c>/v1</c> route. Checks the compiled references, the type references in the IL and the project files.
/// </summary>
public partial class ConsumerApiDependencyTests
{
    private static readonly string ConsumerAssemblyPath = typeof(ConsumerAuthOptions).Assembly.Location;

    private static readonly string[] AllowedInfrastructureNamespaces = ["Tevrin.Infrastructure.Persistence", "Tevrin.Infrastructure.Security"];

    [Fact]
    public void FR502_consumer_api_references_no_api_or_auth_assembly()
    {
        // FR-579 (1.1.0): the official packs are one project, Tevrin.Packs, which the host references (it calls
        // AddOfficialPacks()); no other pack assembly.
        var offending = typeof(ConsumerAuthOptions).Assembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .Where(name => name is "Tevrin.Api" or "Tevrin.Auth" || (name.StartsWith("Tevrin.Pack", StringComparison.OrdinalIgnoreCase) && name != "Tevrin.Packs"))
            .ToList();

        Assert.Empty(offending);
    }

    [Fact]
    public void FR502_FR579_consumer_api_project_references_only_hosting_platform_packs_and_engine_api()
    {
        var project = XDocument.Load(Path.Combine(SourceRoot(), "Tevrin.ConsumerApi", "Tevrin.ConsumerApi.csproj"));

        Assert.Equal(
            ["Tevrin.Engine.Api", "Tevrin.Hosting", "Tevrin.Packs", "Tevrin.Platform"],
            project.Descendants("ProjectReference")
                .Select(e => Path.GetFileNameWithoutExtension(((string?)e.Attribute("Include") ?? string.Empty).Replace((char)92, '/')))
                .Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FR502_consumer_api_uses_only_the_persistence_and_security_namespaces_of_infrastructure()
    {
        var offending = AllTypeReferences()
            .Where(t => t.Assembly == "Tevrin.Infrastructure")
            .Select(t => t.Namespace)
            .Where(ns => !AllowedInfrastructureNamespaces.Any(allowed => ns == allowed || ns.StartsWith(allowed + ".", StringComparison.Ordinal)))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.Empty(offending);
    }

    /// <summary>Scope: the types the consumer API's own IL references. <c>AddAuthentication()</c> still registers Data
    /// Protection's services; that the host never resolves them is checked at run time by
    /// <c>ConsumerApiHostTests.FR489_FR502_the_host_never_resolves_data_protection</c> (a recording provider).</summary>
    [Fact]
    public void FR489_FR502_consumer_api_code_references_no_data_protection_cookie_or_secret_protector_type()
    {
        var offending = AllTypeReferences()
            .Where(t => t.Namespace.StartsWith("Microsoft.AspNetCore.DataProtection", StringComparison.Ordinal)
                || t.Namespace.StartsWith("Microsoft.AspNetCore.Authentication.Cookies", StringComparison.Ordinal)
                || t.Name is "ISecretProtector" or "ISecretProtectors" or "CookieOptions" or "DataProtectionSetup")
            .Select(t => $"{t.Namespace}.{t.Name}")
            .Distinct(StringComparer.Ordinal)
            .ToList();

        Assert.Empty(offending);
    }

    [Fact]
    public void FR502_the_v1_route_pattern_sees_a_group_without_the_leading_slash()
    {
        Assert.Matches(ConsumerRoute(), "app.MapGroup(\"v1\")");
        Assert.Matches(ConsumerRoute(), "group.MapGet(\"v1/workflows\", h)");
        Assert.Matches(ConsumerRoute(), "app.MapGroup(\"/v1\")");
        Assert.DoesNotMatch(ConsumerRoute(), "document.Info.Version = \"v1\";");
    }

    [Fact]
    public void FR502_api_maps_no_v1_route()
    {
        var offending = Directory.EnumerateFiles(Path.Combine(SourceRoot(), "Tevrin.Api"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => ConsumerRoute().IsMatch(File.ReadAllText(path)))
            .ToList();

        Assert.Empty(offending);
    }

    [Fact]
    public void FR502_consumer_api_maps_no_connect_or_api_route()
    {
        var offending = Directory.EnumerateFiles(Path.Combine(SourceRoot(), "Tevrin.ConsumerApi"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(path => OtherHostRoute().IsMatch(File.ReadAllText(path)))
            .ToList();

        Assert.Empty(offending);
    }

    /// <summary>A route of the consumer API: any <c>"/v1"</c> or <c>"/v1/…"</c> literal, or a <c>Map…("v1…")</c> call
    /// without the leading slash (<c>MapGroup("v1")</c>). A bare <c>"v1"</c> elsewhere (a document version) isn't a route.</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"""/v1(/|"")|Map\w*\(\s*@?""v1(/|"")")]
    private static partial System.Text.RegularExpressions.Regex ConsumerRoute();

    /// <summary>A route literal of the auth host or the API: <c>"/connect/…"</c>, <c>"/.well-known/…"</c>, <c>"/api…"</c>.</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"Map\w*\(\s*""/?(connect|\.well-known|api)(/|"")")]
    private static partial System.Text.RegularExpressions.Regex OtherHostRoute();

    private static List<(string Assembly, string Namespace, string Name)> AllTypeReferences()
    {
        using var stream = File.OpenRead(ConsumerAssemblyPath);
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
            var outer = type;
            while (outer.ResolutionScope.Kind == HandleKind.TypeReference)
            {
                outer = reader.GetTypeReference((TypeReferenceHandle)outer.ResolutionScope);
            }

            result.Add((assembly, reader.GetString(outer.Namespace), reader.GetString(type.Name)));
        }

        return result;
    }

    /// <summary><c>backend/src</c>, found by walking up from the test binaries.</summary>
    private static string SourceRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "Tevrin.ConsumerApi", "Tevrin.ConsumerApi.csproj")))
            {
                return Path.Combine(dir.FullName, "src");
            }
        }

        throw new InvalidOperationException($"backend/src not found above {AppContext.BaseDirectory}.");
    }
}
