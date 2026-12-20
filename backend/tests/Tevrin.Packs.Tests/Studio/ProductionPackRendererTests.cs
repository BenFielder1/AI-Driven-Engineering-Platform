using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Tevrin.Engine.Domain.Pipelines;
using S = Tevrin.IntegrationTests.Pipelines.StudioFlowSamples;

namespace Tevrin.Packs.Studio.Tests;

/// <summary>FR-405, §4.92: the production pack layout, against the golden file, and its determinism. FR-621 (1.1.0): the
/// <c>render</c> template (the alias of <c>studio.render</c>, §4.129), run through <see cref="StudioRuleHarness"/>.</summary>
public class ProductionPackRendererTests
{
    private sealed class Inputs(Dictionary<string, string> artifacts, ScriptWarning[] warnings) : IStudioInputsSource
    {
        public Task<string?> ReadArtifactAsync(Guid runId, string artifactKey, CancellationToken cancellationToken) =>
            Task.FromResult(artifacts.GetValueOrDefault(artifactKey));

        public Task<IReadOnlyList<ScriptWarning>> ReadFactCheckWarningsAsync(Guid runId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScriptWarning>>(warnings);
    }

    private static readonly ScriptWarning Warning = new("hook", "finally safe", "'finally safe' is loaded; f1 gives a figure");

    private static string Render(string title = S.TitleV3, string? package = null, string? script = null, string? channel = null, params ScriptWarning[] warnings)
    {
        var artifacts = new Dictionary<string, string>
        {
            [StudioArtifacts.Package] = package ?? S.Package(title),
            [StudioArtifacts.Script] = script ?? S.ScriptFinal,
            [StudioArtifacts.ResearchNotes] = S.Notes,
            [StudioArtifacts.ContentBrief] = S.Brief(),
            [StudioArtifacts.ChannelProfile] = channel ?? S.ChannelProfile,
        };
        var result = StudioRuleHarness.Handler(StudioRules.Render, new Inputs(artifacts, warnings))
            .ExecuteAsync(new StageHandlerContext(Guid.CreateVersion7(), Guid.CreateVersion7(), "render", FactBag.Empty), TestContext.Current.CancellationToken)
            .GetAwaiter().GetResult();
        Assert.Equal(StageHandlerOutcome.Completed, result.Outcome);
        return result.Output!;
    }

    /// <summary>A script of <paramref name="words"/> spoken words (all in the hook).</summary>
    private static string Words(int words) =>
        new JsonObject
        {
            ["hook"] = new JsonObject { ["text"] = string.Join(' ', Enumerable.Repeat("w", words)), ["factIds"] = new JsonArray() },
            ["sections"] = new JsonArray(),
            ["outro"] = new JsonObject { ["text"] = "", ["factIds"] = new JsonArray() },
        }.ToJsonString();

    private static string Channel(int wpm) => new JsonObject { ["channelName"] = "c", ["wordsPerMinute"] = wpm }.ToJsonString();

    [Fact]
    public void FR405_the_4_92_layout_matches_the_golden_production_pack()
    {
        var golden = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Golden", "production_pack.md")).ReplaceLineEndings("\n");

        Assert.Equal(golden, Render(warnings: Warning));
    }

    [Fact]
    public void FR405_the_same_inputs_give_the_same_bytes()
    {
        var first = Encoding.UTF8.GetBytes(Render(warnings: Warning));
        var second = Encoding.UTF8.GetBytes(Render(warnings: Warning));

        Assert.Equal(SHA256.HashData(first), SHA256.HashData(second));
    }

    [Fact]
    public void FR405_no_trailing_whitespace_newline_endings_and_none_when_there_are_no_warnings()
    {
        var pack = Render();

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
        var package = JsonNode.Parse(S.Package(S.TitleV3))!;
        package["description"] = " ";
        package["thumbnailBrief"] = "";

        var pack = Render(package: package.ToJsonString());

        Assert.Contains("## Thumbnail\n\n**Inflation at 2.3%**:\n\n## Description\n\n## Script", pack, StringComparison.Ordinal);
        Assert.Contains("\n\n## Sources\n\n- f1:", pack, StringComparison.Ordinal);
    }

    [Fact]
    public void FR405_section_times_round_down_to_whole_seconds()
    {
        // The runtime line shows the clock of all the spoken words.
        Assert.Contains("> Runtime ~0:00 at 150 wpm", Render(script: Words(0), channel: Channel(150)), StringComparison.Ordinal);
        Assert.Contains("> Runtime ~0:03 at 150 wpm", Render(script: Words(9), channel: Channel(150)), StringComparison.Ordinal);
        Assert.Contains("> Runtime ~8:12 at 150 wpm", Render(script: Words(1230), channel: Channel(150)), StringComparison.Ordinal);
        Assert.Contains("> Runtime ~10:00 at 150 wpm", Render(script: Words(1500), channel: Channel(150)), StringComparison.Ordinal);
        Assert.Contains("> Runtime ~0:04 at 130 wpm", Render(script: Words(9), channel: Channel(130)), StringComparison.Ordinal);
    }
}
