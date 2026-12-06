using System.IO.Compression;
using System.Text;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Runtime.Packs;

namespace Tevrin.Engine.Tests.Packs;

/// <summary>FR-462, §4.103 (1.0.0 M90): the checks on an uploaded pack .zip or pack files. Every file is checked and every
/// problem reported; a problem stops the import.</summary>
public sealed class PackArchiveTests
{
    private const string Agent = "---\ntitle: Writer\n---\nWrite a note.\n";

    [Fact]
    public void FR462_4_103_a_zip_with_a_3_MB_file_an_unknown_file_type_and_a_dotdot_path_gives_three_problems_and_changes_nothing()
    {
        var zip = Zip(
            ("agents/writer.md", Text(Agent)),
            ("agents/big.md", Text(new string('a', 3 * 1024 * 1024))),
            ("notes.txt", Text("hello")),
            ("../x", Text("x")));

        var files = PackArchive.ReadZip("pack.zip", zip);
        var plan = PackImportPlanner.Plan(UserPackContent.Empty, PackImportReader.Read(files), TestContext.Current.CancellationToken);

        Assert.Equal(["agents/big.md", "notes.txt", "../x"], files.Problems.Select(p => p.Path));
        Assert.Equal(3, plan.Problems.Count);
        Assert.False(plan.IsValid);
    }

    [Fact]
    public void FR462_4_103_a_forged_size_never_lets_an_entry_inflate_past_its_cap()
    {
        // A zip bomb's headers declare a tiny size; the entry is read only up to the declared size (the runtime stops
        // there) and never past 2 MB (the reader's own count), so nothing larger reaches the parser.
        var zip = Zip(("agents/bomb.md", Text(new string('a', 3 * 1024 * 1024))));
        SetDeclaredSize(zip, 100);

        var files = PackArchive.ReadZip("pack.zip", zip);

        Assert.All(files.Files, f => Assert.True(f.Text.Length <= 100, $"{f.Path} read {f.Text.Length} characters"));
        Assert.Equal(1, files.Files.Count + files.Problems.Count);
    }

    [Fact]
    public void FR462_4_103_files_over_20_MB_in_total_stop_the_read_at_the_file_that_crosses_it()
    {
        var entries = Enumerable.Range(1, 11).Select(i => ($"agents/a{i:00}.md", Text(new string('a', 2_000_000)))).ToArray();

        var files = PackArchive.ReadZip("pack.zip", Zip(entries));

        var problem = Assert.Single(files.Problems);
        Assert.Equal("agents/a11.md", problem.Path);
        Assert.Contains("20 MB", problem.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR462_4_103_a_zip_over_5_MB_over_200_entries_or_not_a_zip_is_one_problem()
    {
        var big = PackArchive.ReadZip("big.zip", new byte[PackArchive.MaxZipBytes + 1]);
        var many = PackArchive.ReadZip("many.zip", Zip([.. Enumerable.Range(0, 201).Select(i => ($"agents/a{i}.md", Text(Agent)))]));
        var junk = PackArchive.ReadZip("junk.zip", Text("not a zip"));

        Assert.Equal("The zip is larger than 5 MB.", Assert.Single(big.Problems).Message);
        Assert.Contains("201 entries", Assert.Single(many.Problems).Message, StringComparison.Ordinal);
        Assert.Equal(("junk.zip", "The file isn't a valid zip."), (Assert.Single(junk.Problems).Path, junk.Problems[0].Message));
    }

    [Fact]
    public void FR462_4_103_symlinks_absolute_paths_backslashes_dot_segments_and_foreign_folders_are_refused()
    {
        var zip = Zip(
            archive =>
            {
                var link = archive.CreateEntry("agents/link.md");
                link.ExternalAttributes = unchecked((int)(0xA1FFu << 16));
                using (var stream = link.Open())
                {
                    stream.Write(Text("../../etc/passwd"));
                }
            },
            ("/agents/abs.md", Text(Agent)),
            ("C:/agents/drive.md", Text(Agent)),
            ("agents\\back.md", Text(Agent)),
            ("agents/./dot.md", Text(Agent)),
            ("flows/wrong-folder.md", Text(Agent)),
            ("agents/", []),
            ("docs/", []));

        var files = PackArchive.ReadZip("pack.zip", zip);

        Assert.Equal(
            ["agents/link.md", "/agents/abs.md", "C:/agents/drive.md", "agents\\back.md", "agents/./dot.md", "flows/wrong-folder.md", "docs/"],
            files.Problems.Select(p => p.Path));
        Assert.Contains("Symbolic links", files.Problems[0].Message, StringComparison.Ordinal);
        Assert.Empty(files.Files);
    }

    [Fact]
    public void FR462_4_103_a_file_that_isnt_UTF_8_text_is_refused_and_a_BOM_is_dropped()
    {
        var zip = Zip(("agents/binary.md", [0xFF, 0xFE, 0x41]), ("agents/nul.md", Text("a\0b")), ("agents/bom.md", [0xEF, 0xBB, 0xBF, .. Text(Agent)]));

        var files = PackArchive.ReadZip("pack.zip", zip);

        Assert.Equal(["agents/binary.md", "agents/nul.md"], files.Problems.Select(p => p.Path));
        Assert.Equal(Agent, Assert.Single(files.Files).Text);
    }

    [Theory]
    [InlineData("tevrin-pack.yaml", PackFileKind.Manifest, "")]
    [InlineData("agents/writer.md", PackFileKind.Agent, "writer")]
    [InlineData("artifacts/post_draft.schema.json", PackFileKind.Artifact, "post_draft")]
    [InlineData("tools/lookup.tool.json", PackFileKind.Tool, "lookup")]
    [InlineData("rules/price.rule.yaml", PackFileKind.Rule, "price")]
    [InlineData("flows/panel.flow.yaml", PackFileKind.Flow, "panel")]
    [InlineData("pipelines/triage.pipeline.yaml", PackFileKind.Pipeline, "triage")]
    public void FR462_the_pack_layout_names_each_kind_by_folder_and_extension(string path, PackFileKind kind, string key)
    {
        Assert.Equal((kind, key), PackArchive.Classify(path, inArchive: true));
        Assert.Null(PackArchive.Classify("agents/x/y.md", inArchive: true));
        Assert.Null(PackArchive.Classify("writer.md", inArchive: true));
    }

    [Fact]
    public void FR462_single_files_are_read_by_name_and_a_zip_cant_be_mixed_with_them()
    {
        var read = PackArchive.Read(
        [
            new PackUpload("writer.md", Text(Agent)),
            new PackUpload("C:\\Users\\me\\post_draft.schema.json", Text("{}")),
            new PackUpload("pack.zip", Zip(("agents/x.md", Text(Agent)))),
            new PackUpload("notes.txt", Text("x")),
            new PackUpload("big.md", new byte[PackArchive.MaxEntryBytes + 1]),
        ]);

        Assert.Equal([("writer.md", PackFileKind.Agent, "writer"), ("post_draft.schema.json", PackFileKind.Artifact, "post_draft")],
            read.Files.Select(f => (f.Path, f.Kind, f.Key)));
        Assert.Equal(["pack.zip", "notes.txt", "big.md"], read.Problems.Select(p => p.Path));
        Assert.Single(PackArchive.Read([]).Problems);
    }

    internal static byte[] Text(string text) => Encoding.UTF8.GetBytes(text);

    internal static byte[] Zip(params (string Path, byte[] Bytes)[] entries) => Zip(_ => { }, entries);

    private static byte[] Zip(Action<ZipArchive> first, params (string Path, byte[] Bytes)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            first(archive);
            foreach (var (path, bytes) in entries)
            {
                using var stream = archive.CreateEntry(path, CompressionLevel.Optimal).Open();
                stream.Write(bytes);
            }
        }

        return buffer.ToArray();
    }

    /// <summary>Rewrites every local and central header's uncompressed size (a forged, too-small size).</summary>
    private static void SetDeclaredSize(byte[] zip, int size)
    {
        for (var i = 0; i + 4 <= zip.Length; i++)
        {
            var offset = zip[i] == 0x50 && zip[i + 1] == 0x4B
                ? (zip[i + 2], zip[i + 3]) switch { (3, 4) => 22, (1, 2) => 24, _ => -1 }
                : -1;
            if (offset > 0 && i + offset + 4 <= zip.Length)
            {
                BitConverter.TryWriteBytes(zip.AsSpan(i + offset, 4), size);
            }
        }
    }
}
