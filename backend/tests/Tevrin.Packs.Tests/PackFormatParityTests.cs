using System.Security.Cryptography;
using System.Text;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Tests;

/// <summary>
/// FR-623 (1.1.0): the official packs load through the import reader from their folders in the 1.0.0 import format, and
/// register exactly what they registered before the move: every definition (by hash, in order), schema, prompt template
/// (byte for byte), rule file, guard, handler, job type, context name and alias. Each pack's fingerprint below was taken
/// from the registration before the folders moved to the import format.
/// </summary>
public class PackFormatParityTests
{
    public static TheoryData<string, string> Fingerprints() => new()
    {
        { "careers", "1ed11ed1ecf4aa38ea7ebcd20caafadb1d1dc6eae06fd6520050ea861a1e7b00" },
        { "coach", "56852b0872f6602f5875d3706cd7414cafb2382f5159b67ae1118747b2d7a1e6" },
        { "forecasting", "82e359d6f371fd60c462901c8097512e0e2ad7ca63f7fd7c6659f4d9b1a842ee" },
        { "markets", "c57d0096382815d26af066fe97f79d88cd688becd3dd34afd4861356233165b3" },
        { "studio", "6fa1631fcd9176358af582b101bf7464d0669526bcbb620d4b57bf55c2498b1c" },
    };

    [Theory]
    [MemberData(nameof(Fingerprints))]
    public void FR623_the_folder_registers_what_it_did_before_the_import_format(string id, string fingerprint)
    {
        Assert.Equal(fingerprint, Fingerprint(id));
    }

    /// <summary>The SHA-256 of everything pack <paramref name="id"/> registers, in a fixed order.</summary>
    internal static string Fingerprint(string id)
    {
        var registration = new PackRegistration(id);
        OfficialPacks.Discover().Single(p => p.Id == id).Register(registration);
        var text = new StringBuilder();
        foreach (var definition in registration.Definitions)
        {
            var parsed = PipelineDefinitionLoader.Parse(definition.Yaml);
            text.Append("definition ").Append(definition.Name).Append(' ').Append(DefinitionHash.Compute(parsed.Definition!)).Append(' ')
                .Append(Sha(definition.Yaml)).Append('\n');
        }

        Section(text, "schema", registration.Schemas);
        Section(text, "prompt", registration.Prompts);
        Section(text, "rule", registration.Rules.ToDictionary(r => r.Name, r => r.Yaml, StringComparer.Ordinal));
        Section(text, "alias", registration.Aliases);
        foreach (var (kind, names) in new[]
        {
            ("guard", registration.Guards), ("handler", registration.Handlers), ("job-type", registration.JobTypes),
            ("context", registration.ContextNames), ("tool", registration.Tools), ("setting", registration.Settings),
            ("producer", registration.ProducedArtifacts),
        })
        {
            foreach (var name in names.Order(StringComparer.Ordinal))
            {
                text.Append(kind).Append(' ').Append(name).Append('\n');
            }
        }

        return Sha(text.ToString());
    }

    private static void Section(StringBuilder text, string kind, IReadOnlyDictionary<string, string> entries)
    {
        foreach (var (name, value) in entries.OrderBy(e => e.Key, StringComparer.Ordinal))
        {
            text.Append(kind).Append(' ').Append(name).Append(' ').Append(Sha(value)).Append('\n');
        }
    }

    private static string Sha(string value) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    [Fact]
    public void FR623_the_registry_loads_every_official_pack_with_no_errors()
    {
        var registry = new PipelineRegistry(OfficialPacks.Discover(), [], Array.Empty<JobHandlerRegistration>());

        Assert.Empty(registry.Errors.Select(e => $"{e.Source.Name}: {e.Error.Code} at {e.Error.Path}: {e.Error.Message}"));
    }

    [Fact]
    public void FR623_an_official_folder_is_read_by_the_import_reader_and_its_problems_stop_the_registration()
    {
        var registration = new PackRegistration("sample");
        PackFileText[] files =
        [
            new("agents/Writer.md", "---\ntitle: Writer\n---\nWrite.\n"),
            new("pipelines/x.pipeline.yaml", "pipeline: x\n"),
            new("notes/readme.md", "Not a pack file."),
        ];

        var error = Assert.Throws<InvalidOperationException>(() => registration.AddPackFiles(files));

        // The import reader's own messages: an invalid key and an unknown file type.
        Assert.Contains("agents/Writer.md: The file name 'Writer' isn't a valid key.", error.Message, StringComparison.Ordinal);
        Assert.Contains("notes/readme.md: Unknown file type.", error.Message, StringComparison.Ordinal);
        Assert.Empty(registration.Definitions);
    }

    [Fact]
    public void FR623_an_agent_file_is_the_prompt_template_pack_dot_key_bound_to_its_agent_when_it_names_its_key()
    {
        var registration = new PackRegistration("sample");

        registration.AddPackFiles(
        [
            new("agents/writer.md", "---\nkey: writer\ntitle: Writer\ndescription: Writes.\nprompt_version: 2\n---\nYou write.\n<!-- user -->\nWrite.\n"),
            new("agents/checker.md", "---\ntitle: Checker\ndescription: Checks.\n---\nYou check.\n<!-- user -->\n{{OUTPUT}}\n"),
        ]);

        Assert.Equal("---\nversion: 2\nagent: writer\n---\nYou write.\n<!-- user -->\nWrite.\n", registration.Prompts["sample.writer"]);
        Assert.Equal("---\nversion: 1\n---\nYou check.\n<!-- user -->\n{{OUTPUT}}\n", registration.Prompts["sample.checker"]);
    }

    [Theory]
    [InlineData("model: gpt-x\n")]
    [InlineData("model: gpt-x\nprovider: openai\n")]
    [InlineData("tools: [sample.search]\n")]
    public void FR623_an_official_agent_file_with_a_model_provider_or_tools_is_a_problem_not_dropped(string front)
    {
        var registration = new PackRegistration("sample");
        PackFileText[] files = [new("agents/writer.md", $"---\nkey: writer\ntitle: Writer\n{front}---\nYou write.\n<!-- user -->\nWrite.\n")];

        var error = Assert.Throws<InvalidOperationException>(() => registration.AddPackFiles(files));

        Assert.Contains("agents/writer.md: an official agent's model, provider and tools are its pipelines'", error.Message, StringComparison.Ordinal);
        Assert.Empty(registration.Prompts);
    }

    public static TheoryData<string> Folders() => [.. PackFolders.IdsIn(typeof(OfficialPacks).Assembly)];

    [Theory]
    [MemberData(nameof(Folders))]
    public void FR623_the_manifest_artifacts_and_pipeline_titles_equal_what_the_pipelines_declare(string id)
    {
        var files = OfficialPacks.Discover().Single(p => p.Id == id).PackFiles();
        Assert.Contains(files, f => f.Path == EmbeddedPack.ManifestFile);
        var import = Engine.Runtime.Packs.PackFolderReader.Read(files);
        Assert.Empty(import.Problems.Select(p => $"{p.Path}: {p.Message}"));
        var definitions = import.Pipelines.Select(p => PipelineDefinitionLoader.Parse(p.Yaml).Definition!).ToList();

        // Every artefact a pipeline declares has a manifest entry with its settings, and the manifest has no other.
        var manifest = import.Templates.Where(t => t.Meta is not null).ToDictionary(t => t.Key, t => t.Meta!, StringComparer.Ordinal);
        Assert.Equal(
            definitions.SelectMany(d => d.Artifacts).Select(a => a.Key).Distinct().Order(StringComparer.Ordinal),
            manifest.Keys.Order(StringComparer.Ordinal));
        Assert.All(definitions.SelectMany(d => d.Artifacts.Select(a => (d.Pipeline, Artifact: a))), declared =>
        {
            var meta = manifest[declared.Artifact.Key];
            Assert.Equal(
                (declared.Artifact.Title, declared.Artifact.Format.ToString(), declared.Artifact.Approval, declared.Artifact.Cascade, declared.Artifact.Scope, declared.Artifact.Input),
                (meta.Title, meta.Format.ToString(), meta.Approval, meta.Cascade, meta.Scope, meta.Input));
        });

        // Every pipeline has the manifest title its definition declares.
        Assert.Equal(definitions.Select(d => (d.Pipeline, d.Title)), import.Pipelines.Select(p => (p.Key, p.Title ?? string.Empty)));
    }
}
