using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Runtime.Pipelines;

namespace Tevrin.Packs.Tests;

/// <summary>
/// FR-624, §4.131 (1.1.0): a project copy of an official pack starts as the pack's folder read as user pack content
/// (<see cref="OfficialPackCopies.Read"/>). Compiled with its origin's names (<see cref="UserPackRuns.NamesOf"/>: the
/// origin's pipeline ids stay its own, and its built-ins, prompt contexts and unchanged data sources are kept), the copy
/// has no problem, so it runs as the official pack does; any other user pack still can't use them.
/// </summary>
public class OfficialPackCopyTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly PipelineRegistry Registry = new(OfficialPacks.Discover(), [], Array.Empty<JobHandlerRegistration>());

    private static OfficialPackContent Copy(string id) =>
        OfficialPackCopies.Read(id, OfficialPacks.Discover().OfType<EmbeddedPack>().Single(p => p.Id == id).PackFiles(), Ct);

    public static TheoryData<string> Runnable() => ["careers", "coach", "forecasting", "markets", "studio"];

    [Theory]
    [MemberData(nameof(Runnable))]
    public void FR624_an_official_packs_copy_compiles_with_no_problem_against_its_origins_names(string id)
    {
        var copy = Copy(id);

        var compilation = UserPackCompiler.Compile(copy.Content, slug: null, UserPackRuns.NamesOf(Registry, id), Ct);

        Assert.Empty(compilation.Diagnostics.Select(d => $"{d.Pipeline} {d.Code} {d.Path}: {d.Message}"));
        Assert.Empty(compilation.RuleDiagnostics.Select(d => $"{d.Rule}: {d.Message}"));
        Assert.True(compilation.CanRun);
        Assert.Equal(
            Registry.Definitions.Where(d => d.PackId == id && d.Definition is not null).Select(d => d.Definition!.Pipeline).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal),
            compilation.Definitions.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void FR624_a_copys_pipelines_name_its_own_agents_prompts()
    {
        var copy = Copy("careers");

        var yaml = Assert.Single(copy.Content.Pipelines, p => p.Key == "job-application").Yaml!;
        Assert.Contains("prompt: cv-tailor", yaml, StringComparison.Ordinal);
        Assert.DoesNotContain("prompt: careers.", yaml, StringComparison.Ordinal);
        Assert.Contains(copy.Content.Agents, a => a.Key == "cv-tailor" && a.Prompt.Length > 0);
    }

    [Fact]
    public void FR624_the_content_hash_is_stable_and_follows_the_folder()
    {
        var files = OfficialPacks.Discover().OfType<EmbeddedPack>().Single(p => p.Id == "careers").PackFiles();

        var hash = OfficialPackCopy.ContentHash(files);

        Assert.Equal(hash, Copy("careers").ContentHash);
        Assert.Equal(hash, OfficialPackCopy.ContentHash([.. files.Reverse()]));
        Assert.Equal(hash, OfficialPackCopy.ContentHash([.. files.Select(f => f with { Text = f.Text.Replace("\n", "\r\n", StringComparison.Ordinal) })]));
        var changed = files.Select(f => f.Path.EndsWith("cv-tailor.md", StringComparison.Ordinal) ? f with { Text = f.Text + "\nBe brief." } : f).ToList();
        Assert.NotEqual(hash, OfficialPackCopy.ContentHash(changed));
        Assert.Matches("^[0-9a-f]{64}$", hash);
    }

    [Fact]
    public void FR624_a_copy_keeps_its_origins_built_ins_and_any_other_user_pack_still_gets_DEF_USER_PACK_CODE()
    {
        var markets = Copy("markets").Content;

        var asCopy = UserPackCompiler.Compile(markets, slug: null, UserPackRuns.NamesOf(Registry, "markets"), Ct);
        var asOwn = UserPackCompiler.Compile(markets, slug: null, UserPackRuns.NamesOf(Registry), Ct);
        var asCoachCopy = UserPackCompiler.Compile(markets, slug: null, UserPackRuns.NamesOf(Registry, "coach"), Ct);

        Assert.DoesNotContain(asCopy.Diagnostics, d => d.Code == DefinitionErrorCodes.UserPackCode);
        Assert.Contains(asOwn.Diagnostics, d => d.Code == DefinitionErrorCodes.UserPackCode && d.Message.Contains("'markets.case-grounding'", StringComparison.Ordinal));
        Assert.Contains(asCoachCopy.Diagnostics, d => d.Code == DefinitionErrorCodes.UserPackCode && d.Message.Contains("'markets.grade'", StringComparison.Ordinal));
        Assert.Contains(asOwn.Diagnostics, d => d.Code == DefinitionErrorCodes.UserPackReference && d.Path == "pipeline");
    }

    [Fact]
    public void FR624_a_forecasting_copy_keeps_its_official_data_sources_while_they_are_unchanged()
    {
        var copy = Copy("forecasting").Content;
        var names = UserPackRuns.NamesOf(Registry, "forecasting");

        var compiled = UserPackCompiler.Compile(copy, slug: null, names, Ct);

        Assert.True(compiled.CanRun);
        var version = UserPackVersion.FromSnapshot(compiled.Snapshot!)!;
        Assert.Equal("forecasting", version.Official!.PackId);
        Assert.Equal(["polymarket-market", "polymarket-price"], version.Official.DataSources.Order(StringComparer.Ordinal));
        Assert.NotNull(version.Rules.Find("polymarket-market"));

        // Edited, it is a user pack's data source: the official-only fields are problems again.
        var edited = copy with
        {
            Rules = [.. copy.Rules.Select(r => r.Key == "polymarket-price" ? r with { Definition = r.Definition.Replace("\"/", "\"/v2/", StringComparison.Ordinal) } : r)],
        };
        var editedCompile = UserPackCompiler.Compile(edited, slug: null, names, Ct);
        Assert.Contains(editedCompile.RuleDiagnostics, d => d.Rule == "polymarket-price" && d.Code == DefinitionErrorCodes.UserPackField);
        Assert.DoesNotContain(editedCompile.RuleDiagnostics, d => d.Rule == "polymarket-market");

        // Any other user pack gets the problems.
        var other = UserPackCompiler.Compile(copy, slug: null, UserPackRuns.NamesOf(Registry, "markets"), Ct);
        Assert.Contains(other.RuleDiagnostics, d => d.Rule == "polymarket-market" && d.Code == DefinitionErrorCodes.UserPackField);
        Assert.Null(other.Snapshot is null ? null : UserPackVersion.FromSnapshot(other.Snapshot)?.Official);
    }

    [Fact]
    public void FR624_a_copy_with_an_edited_prompt_differs_by_that_agent_only()
    {
        var origin = Copy("careers").Content;
        var copy = origin with
        {
            Agents = [.. origin.Agents.Select(a => a.Key == "cv-tailor" ? a with { Prompt = a.Prompt + "\nKeep it to one page.", PromptVersion = a.PromptVersion + 1 } : a)],
        };

        Assert.Empty(PackCopyDiff.Compare(origin, origin));
        Assert.Equal([new PackComponentDifference(PackComponentKind.Agent, "cv-tailor", PackComponentChange.Changed)], PackCopyDiff.Compare(origin, copy));
    }
}
