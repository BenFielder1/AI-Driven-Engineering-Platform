using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Tests;

/// <summary>
/// FR-579 (1.1.0) acceptance: given a test-only folder <c>Packs/sample/</c> with a definition and a prompt (embedded in
/// this test assembly as <c>Tevrin.Packs</c> embeds its folders), when the registry loads the assembly's pack folders,
/// then <c>sample</c> is registered, with no pack class or other code naming it.
/// </summary>
public class SamplePackFolderTests
{
    private static readonly System.Reflection.Assembly TestAssembly = typeof(SamplePackFolderTests).Assembly;

    [Fact]
    public void FR579_a_new_folder_is_a_new_pack()
    {
        var pack = Assert.Single(PackFolders.Discover(TestAssembly));

        Assert.Equal("sample", pack.Id);
        Assert.IsType<FolderPack>(pack);
    }

    [Fact]
    public void FR579_the_registry_registers_the_sample_folder_with_its_definition_and_prompt()
    {
        var registry = new PipelineRegistry(PackFolders.Discover(TestAssembly), [], Array.Empty<JobHandlerRegistration>());

        Assert.Empty(registry.Errors.Select(e => $"{e.Error.Code} at {e.Error.Path}: {e.Error.Message}"));
        Assert.True(registry.TryGet("sample", out var loaded));
        Assert.Equal(("sample", "sample.pipeline.yaml"), (loaded.PackId, loaded.Name));
        Assert.Equal(RunControl.Engine, registry.RunControlOf("sample"));
        var registration = Assert.Single(registry.Packs);
        Assert.Equal(["sample.writer"], registration.Prompts.Keys);
        Assert.Equal(PackFolderTests.FolderFiles(TestAssembly, "sample"), ["Definitions/sample.pipeline.yaml", "Prompts/sample.writer.md"]);
    }

    [Fact]
    public void FR579_with_the_official_packs_the_sample_folder_comes_after_them()
    {
        var packs = OfficialPacks.Discover().Concat(PackFolders.Discover(TestAssembly)).ToList();
        var registry = new PipelineRegistry(packs, [], Array.Empty<JobHandlerRegistration>());

        Assert.Empty(registry.Errors.Select(e => $"{e.Source.Name}: {e.Error.Code} at {e.Error.Path}"));
        Assert.Equal(["coach", "careers", "studio", "forecasting", "markets", "sample"], registry.Packs.Select(p => p.PackId));
    }

    [Fact]
    public void FR579_the_registration_sequence_only_orders_the_folders()
    {
        // Every official folder is named once; a name with no folder adds nothing, and an unnamed folder is still found.
        Assert.Equal(PackFolders.IdsIn(typeof(OfficialPacks).Assembly), OfficialPacks.RegistrationSequence.Order(StringComparer.Ordinal));
        Assert.Equal(["sample"], PackFolders.Discover(TestAssembly, ["markets", "sample"]).Select(p => p.Id));
        Assert.Equal(["sample"], PackFolders.Discover(TestAssembly, ["markets"]).Select(p => p.Id));
    }
}
