using System.Security.Cryptography;
using System.Text;
using S = Tevrin.IntegrationTests.Pipelines.StudioFlowSamples;

namespace Tevrin.Packs.Studio.Tests;

/// <summary>FR-405, §4.92: the production pack layout, against the golden file, and its determinism.</summary>
public class ProductionPackRendererTests
{
    private static ProductionInputs Inputs(string title = S.TitleV3, params ScriptWarning[] warnings) => new(
        Package.Read(S.Package(title)),
        Script.Read(S.ScriptFinal),
        ResearchNotes.Read(S.Notes),
        ContentBrief.Read(S.Brief()),
        ChannelProfile.Read(S.ChannelProfile),
        warnings);

    private static readonly ScriptWarning Warning = new("hook", "finally safe", "'finally safe' is loaded; f1 gives a figure");

    [Fact]
    public void FR405_the_4_92_layout_matches_the_golden_production_pack()
    {
        var golden = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Golden", "production_pack.md")).ReplaceLineEndings("\n");

        Assert.Equal(golden, ProductionPackRenderer.Render(Inputs(S.TitleV3, Warning)));
    }

    [Fact]
    public void FR405_the_same_inputs_give_the_same_bytes()
    {
        var first = Encoding.UTF8.GetBytes(ProductionPackRenderer.Render(Inputs(S.TitleV3, Warning)));
        var second = Encoding.UTF8.GetBytes(ProductionPackRenderer.Render(Inputs(S.TitleV3, Warning)));

        Assert.Equal(SHA256.HashData(first), SHA256.HashData(second));
    }

    [Fact]
    public void FR405_no_trailing_whitespace_newline_endings_and_none_when_there_are_no_warnings()
    {
        var pack = ProductionPackRenderer.Render(Inputs());

        Assert.DoesNotContain('\r', pack);
        Assert.All(pack.Split('\n'), line => Assert.Equal(line.TrimEnd(), line));
        Assert.EndsWith("savings.\n\n## Sources\n\n- f1", pack[..(pack.IndexOf("- f1", StringComparison.Ordinal) + 4)], StringComparison.Ordinal);
        Assert.Contains("> Fact-checker warnings: none\n\n## Thumbnail", pack, StringComparison.Ordinal);
        Assert.Contains("Review before publishing: Tevrin publishes nothing.", pack, StringComparison.Ordinal);
        Assert.EndsWith("undated)\n", pack, StringComparison.Ordinal);
    }

    [Fact]
    public void FR405_the_4_92_headings_are_always_present_and_an_empty_body_is_left_out()
    {
        var inputs = Inputs() with { Package = Package.Read(S.Package(S.TitleV3)) with { Description = " ", ThumbnailBrief = "" } };

        var pack = ProductionPackRenderer.Render(inputs);

        Assert.Contains("## Thumbnail\n\n**Inflation at 2.3%**:\n\n## Description\n\n## Script", pack, StringComparison.Ordinal);
        Assert.Contains("\n\n## Sources\n\n- f1:", pack, StringComparison.Ordinal);
    }

    [Fact]
    public void FR405_section_times_round_down_to_whole_seconds()
    {
        Assert.Equal("0:00", ProductionPackRenderer.Clock(0, 150));
        Assert.Equal("0:03", ProductionPackRenderer.Clock(9, 150));
        Assert.Equal("8:12", ProductionPackRenderer.Clock(1230, 150));
        Assert.Equal("10:00", ProductionPackRenderer.Clock(1500, 150));
        Assert.Equal("0:04", ProductionPackRenderer.Clock(9, 130));
    }
}
