using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Tests;

/// <summary>
/// FR-580 (1.1.0): every pack folder of <c>Tevrin.Packs</c> (<c>Packs/&lt;pack id&gt;/</c>) is loaded and checked the same
/// way, so a new pack folder is covered with no new test code: its definitions load and pass the §4.49 validator, its
/// schemas are JSON, every rule file loads and passes its own examples (FR-513), and every file in the folder (FR-623:
/// the 1.0.0 import format) is registered. FR-579: <see cref="OfficialPacks.AddOfficialPacks"/> registers every folder, in the order 1.0.0 did.
/// </summary>
public class PackFolderTests
{
    /// <summary>Every pack folder's id, one test case each.</summary>
    public static TheoryData<string> Folders() => [.. PackFolders.IdsIn(typeof(OfficialPacks).Assembly)];

    private static readonly string[] ResourceKinds =
    [
        EmbeddedPack.PipelinesFolder, EmbeddedPack.ArtifactsFolder, EmbeddedPack.AgentsFolder, EmbeddedPack.RulesFolder,
    ];

    private static EmbeddedPack PackOf(string id) => OfficialPacks.Discover().Single(p => p.Id == id);

    private static PackRegistration Registration(string id)
    {
        var registration = new PackRegistration(id);
        PackOf(id).Register(registration);
        return registration;
    }

    [Fact]
    public void FR579_the_official_packs_are_the_five_folders()
    {
        Assert.Equal(["careers", "coach", "forecasting", "markets", "studio"], PackFolders.IdsIn(typeof(OfficialPacks).Assembly));
    }

    [Theory]
    [MemberData(nameof(Folders))]
    public void FR580_the_folder_loads_and_its_definitions_pass_the_validator(string id)
    {
        var registry = new PipelineRegistry([PackOf(id)], [], Array.Empty<JobHandlerRegistration>());

        Assert.Empty(registry.Errors.Select(e => $"{e.Source.Name}: {e.Error.Code} at {e.Error.Path}: {e.Error.Message}"));
        Assert.NotEmpty(registry.Definitions);
        Assert.All(registry.Definitions, d => Assert.True(d.IsValid, d.Name));
    }

    [Theory]
    [MemberData(nameof(Folders))]
    public void FR580_the_folder_schemas_are_json_objects(string id)
    {
        Assert.All(Registration(id).Schemas, schema =>
        {
            using var document = JsonDocument.Parse(schema.Value);
            Assert.Equal(JsonValueKind.Object, document.RootElement.ValueKind);
        });
    }

    [Theory]
    [MemberData(nameof(Folders))]
    public void FR580_every_rule_file_loads_and_passes_its_examples(string id)
    {
        var registration = Registration(id);
        var rules = Engine.Runtime.Rules.PackRuleSet.Load(registration.Rules);

        Assert.Empty(rules.FileErrors.Select(e => $"{e.File}: {e.Error.Code} {e.Error.Message}"));
        Assert.Empty(rules.Invalid);
        Assert.Equal(registration.Rules.Count, rules.Rules.Count);
    }

    [Theory]
    [MemberData(nameof(Folders))]
    public void FR579_every_file_in_the_folder_is_registered_and_nothing_else(string id)
    {
        var registration = Registration(id);
        // FR-623: a prompt template <pack>.<key> is the agent file agents/<key>.md.
        var registered = registration.Definitions.Select(d => EmbeddedPack.PipelinesFolder + d.Name)
            .Concat(registration.Schemas.Keys.Select(s => EmbeddedPack.ArtifactsFolder + s))
            .Concat(registration.Prompts.Keys.Select(p => EmbeddedPack.AgentsFolder + p[(id.Length + 1)..] + EmbeddedPack.AgentExtension))
            .Concat(registration.Rules.Select(r => EmbeddedPack.RulesFolder + r.Name))
            .Order(StringComparer.Ordinal);

        Assert.Equal(FolderFiles(typeof(OfficialPacks).Assembly, id), registered);
    }

    [Fact]
    public void FR579_add_official_packs_registers_every_folder_in_the_1_0_0_order()
    {
        var packs = new ServiceCollection().AddOfficialPacks()
            .Where(d => d.ServiceType == typeof(IPipelinePack))
            .Select(d => Assert.IsAssignableFrom<IPipelinePack>(d.ImplementationInstance).Id)
            .ToList();

        Assert.Equal(["coach", "careers", "studio", "forecasting", "markets"], packs);
        Assert.Equal(PackFolders.IdsIn(typeof(OfficialPacks).Assembly), packs.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FR579_each_pack_with_compiled_parts_binds_them_through_its_folder()
    {
        // The guards and handlers a pack declares are bound in DI by its folder's IPackServices.
        var services = new ServiceCollection().AddOfficialPacks();
        var bound = services.Where(d => d.ServiceType == typeof(PipelineComponentRegistration))
            .Select(d => Assert.IsType<PipelineComponentRegistration>(d.ImplementationInstance).Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.All(OfficialPacks.Discover(), pack =>
        {
            var registration = new PackRegistration(pack.Id);
            pack.Register(registration);
            Assert.All(registration.Guards.Concat(registration.Handlers), name => Assert.Contains(name, bound));
        });
    }

    /// <summary>The component files in pack <paramref name="id"/>'s folder of <paramref name="assembly"/>, relative to the
    /// folder (FR-623: every path but the manifest).</summary>
    internal static IEnumerable<string> FolderFiles(System.Reflection.Assembly assembly, string id)
    {
        var prefix = EmbeddedPack.FolderOf(id);
        return assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(prefix, StringComparison.Ordinal))
            .Select(n => n[prefix.Length..])
            .Where(n => ResourceKinds.Any(kind => n.StartsWith(kind, StringComparison.Ordinal)))
            .Order(StringComparer.Ordinal);
    }
}
