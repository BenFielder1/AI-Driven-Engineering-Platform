using System.Diagnostics;
using Tevrin.Api.Features.Packs;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Packs;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Packs;

namespace Tevrin.UnitTests.Projects;

/// <summary>
/// FR-626 (1.1.0): the Pack page summary (<see cref="PackPageBuilder"/>, pure) of an official pack, its project copy and a
/// blank draft: pipelines with graphs, agents as role cards, gates, inputs, rules in words, built-ins as locked parts, the
/// copy banner and what a draft is missing; and it builds a full pack well inside the 500 ms budget.
/// </summary>
[Collection(PackPageTiming.Name)]
public class PackPageBuilderTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly PipelineRegistry Registry = new(OfficialPacks.Discover(), [], Array.Empty<JobHandlerRegistration>());

    private static OfficialPackContent Official(string id) =>
        OfficialPackCopies.Read(id, OfficialPacks.Discover().OfType<EmbeddedPack>().Single(p => p.Id == id).PackFiles(), Ct);

    private static Dictionary<string, PipelineDefinition> Registered(UserPackContent content)
    {
        var registered = new Dictionary<string, PipelineDefinition>(StringComparer.Ordinal);
        foreach (var pipeline in content.Pipelines)
        {
            if (Registry.TryGet(pipeline.Key, out var loaded) && loaded.Definition is { } definition)
            {
                registered[pipeline.Key] = definition;
            }
        }

        return registered;
    }

    private static PackPageDto Build(PackSourceDto source, string? origin, UserPackContent content, PackCopyDto? copy = null) =>
        PackPageBuilder.Build(
            new PackPageInput(source, "Pack", "What it does.", content, UserPackRuns.NamesOf(Registry, origin))
            {
                Version = source == PackSourceDto.Official ? null : 7,
                OriginPackId = origin,
                Registered = source == PackSourceDto.Official ? Registered(content) : new Dictionary<string, PipelineDefinition>(StringComparer.Ordinal),
                Copy = copy,
            },
            Ct);

    [Fact]
    public void FR626_an_official_pack_shows_its_pipelines_graphs_role_cards_gates_inputs_and_rules_in_words()
    {
        var page = Build(PackSourceDto.Official, "careers", Official("careers").Content);

        Assert.Equal((PackSourceDto.Official, (uint?)null, (PackDraftStatusDto?)null, (PackCopyDto?)null), (page.Source, page.Version, page.Draft, page.Copy));
        Assert.Equal(["job-application", "job-digest"], page.Pipelines.Select(p => p.Key));
        Assert.All(page.Pipelines, p => Assert.Equal(0, p.Errors));
        Assert.All(page.Pipelines, p => Assert.NotEmpty(p.Graph!.Nodes));
        var tailor = Assert.Single(page.Agents, a => a.Key == "cv-tailor");
        Assert.Contains("tailored_cv", tailor.Writes);
        Assert.Contains("master_cv", tailor.Reads);
        Assert.NotEmpty(page.Gates);
        Assert.All(page.Gates, g => Assert.True(g.Pipeline is "job-application" or "job-digest", g.Pipeline));
        Assert.Contains(page.Inputs, a => a.Key == "job_posting");
        Assert.Contains(page.Inputs, a => a.Key == "master_cv");
        Assert.DoesNotContain(page.Inputs, a => a.Key == "tailored_cv");
        Assert.Equal(10, page.Rules.Count);
        Assert.All(page.Rules, r => Assert.NotEmpty(r.Words));
        Assert.DoesNotContain(page.Rules, r => r.Words.Any(w => w.Contains("has problems", StringComparison.Ordinal)));
        Assert.Empty(page.Hosts); // FR-388: nothing leaves Tevrin
        Assert.Empty(page.BuiltIns); // careers has no compiled code (FR-621)
    }

    [Fact]
    public void FR626_FR622_a_markets_copy_lists_its_built_ins_as_locked_parts_and_is_a_runnable_draft()
    {
        var content = Official("markets").Content;

        var page = Build(PackSourceDto.Copy, "markets", content);

        Assert.Equal(
            ["markets.case-grounding", "markets.grade", "markets.price-snapshot"],
            page.BuiltIns.Select(b => b.Name).Order(StringComparer.Ordinal));
        Assert.All(page.Pipelines, p => Assert.Equal(0, p.Errors));
        Assert.True(page.Draft!.CanRun);
        Assert.Contains(page.Agents, a => a.Key == "bull-rebuttal" || a.Key == "rebuttal");
    }

    [Fact]
    public void FR626_a_copy_carries_its_banner_with_the_differences_and_whether_a_newer_origin_exists()
    {
        var origin = Official("careers");
        var copy = origin.Content with
        {
            Agents = [.. origin.Content.Agents.Select(a => a.Key == "cv-tailor" ? a with { Prompt = a.Prompt + "\nOne page." } : a)],
        };
        var banner = new PackCopyDto(
            Guid.CreateVersion7(), "careers", "Job applications", NewerOriginAvailable: true,
            [.. PackCopyDiff.Compare(origin.Content, copy).Select(d => new PackComponentDifferenceDto(PackImportPlanner.Noun(d.Kind), d.Key, d.Change))],
            [new PackComponentDifferenceDto("rule", "fit-score", PackComponentChange.Changed)]);

        var page = Build(PackSourceDto.Copy, "careers", copy, banner);

        Assert.Equal(PackSourceDto.Copy, page.Source);
        Assert.True(page.Copy!.NewerOriginAvailable);
        var difference = Assert.Single(page.Copy.Differences);
        Assert.Equal(("cv-tailor", PackComponentChange.Changed), (difference.Key, difference.Change));
        Assert.Equal("fit-score", Assert.Single(page.Copy.OriginUpdates).Key);
        Assert.True(page.Draft!.Complete, string.Join("; ", page.Draft.Missing));
    }

    [Fact]
    public void FR626_a_blank_draft_says_what_is_missing()
    {
        var page = Build(PackSourceDto.Own, null, UserPackContent.Empty);

        Assert.Equal(PackSourceDto.Own, page.Source);
        Assert.False(page.Draft!.Complete);
        Assert.Contains("Add a pipeline: the pack has none yet.", page.Draft.Missing);
        Assert.Empty(page.BuiltIns);
        Assert.Null(page.Copy);
    }

    [Fact]
    public void FR626_a_draft_lists_a_rule_with_problems_and_the_pack_reaches_an_operator_set_host()
    {
        // FR-624: a forecasting copy whose Polymarket data source was edited is a user pack's data source, so its
        // official-only fields are problems; the unchanged one still reads from the operator's host.
        var content = Official("forecasting").Content;
        content = content with
        {
            Rules = [.. content.Rules.Select(r => r.Key == "polymarket-price" ? r with { Definition = r.Definition.Replace("\"/", "\"/v2/", StringComparison.Ordinal) } : r)],
        };

        var page = Build(PackSourceDto.Copy, "forecasting", content);

        Assert.False(page.Draft!.CanRun);
        Assert.Contains(page.Draft.Missing, m => m.StartsWith("Rule '", StringComparison.Ordinal) && m.Contains("problem", StringComparison.Ordinal));
        Assert.Contains(RuleWords.SecretHost, page.Hosts);
        Assert.True(Build(PackSourceDto.Copy, "forecasting", Official("forecasting").Content).Draft!.CanRun);
    }

    /// <summary>A pack at <see cref="PackLimits"/>: 30 agents, 5 pipelines of 60 nodes (30 agent stages, 29 gates and the
    /// end), 31 templates and 60 rules (the careers rules, six times over).</summary>
    private static UserPackContent AtLimits()
    {
        var careers = Official("careers").Content;
        var agents = Enumerable.Range(0, PackLimits.MaxAgents)
            .Select(i => new UserPackAgent($"agent-{i}", $"Agent {i}", $"Writes part {i}.", $"Write part {i} of the brief.", 1, null, []))
            .ToList();
        var artifacts = Enumerable.Range(0, 30)
            .Select(i => new UserPackArtifactTemplate($"part_{i}", $"Part {i}", UserPackArtifactFormat.Markdown, null, null, ArtifactApproval.AutoLock, CascadeMode.Downstream, false, ArtifactScope.Run))
            .Prepend(new UserPackArtifactTemplate("brief", "Brief", UserPackArtifactFormat.Markdown, null, null, ArtifactApproval.AutoLock, CascadeMode.Downstream, true, ArtifactScope.Run))
            .ToList();
        var rules = Enumerable.Range(0, PackLimits.MaxRules / careers.Rules.Count)
            .SelectMany(n => careers.Rules.Select(r => r with { Key = n == 0 ? r.Key : $"{r.Key}-{n}" }))
            .ToList();
        var pipelines = Enumerable.Range(0, PackLimits.MaxPipelines).Select(p =>
        {
            var yaml = new System.Text.StringBuilder($$"""
                pipeline: line-{{p}}
                version: 1
                title: Line {{p}}
                triggers: [{ kind: manual }]
                approval_modes: [strict]
                default_approval_mode: strict
                start: [write_0]
                artifacts:
                  brief: { title: Brief, format: markdown, approval: auto_lock, cascade: downstream, input: true }

                """);
            for (var i = 0; i < 30; i++)
            {
                yaml.Append($"  part_{i}: {{ title: Part {i}, format: markdown, approval: auto_lock, cascade: downstream }}\n");
            }

            yaml.Append("statuses:\n  work: { generic: active }\n  done: { generic: completed }\nstages:\n");
            for (var i = 0; i < 30; i++)
            {
                var input = i == 0 ? "brief" : $"part_{i - 1}";
                yaml.Append($"  - id: write_{i}\n    title: Write {i}\n    status: work\n    agent: {{ key: agent-{i}, prompt: agent-{i} }}\n    inputs: [{input}]\n    output: part_{i}\n");
                if (i < 29)
                {
                    yaml.Append($"  - id: check_{i}\n    title: Check {i}\n    status: work\n    gate: {{ type: post_approval, modes: [strict], approves: part_{i} }}\n");
                }
            }

            yaml.Append("  - id: done\n    title: Done\n    status: done\n");
            return new UserPackPipeline($"line-{p}", $"Line {p}", UserPackPipelineMode.Yaml, null, yaml.ToString());
        }).ToList();
        return UserPackContent.Empty with { Agents = agents, Artifacts = artifacts, Rules = rules, Pipelines = pipelines };
    }

    [Fact]
    public void FR626_the_summary_of_a_pack_at_the_pack_limits_builds_within_the_500_ms_budget()
    {
        // This times the builder only (compile, graphs, role cards, rules in words): the endpoint's reads are a fixed
        // number of queries whatever the pack's size, with no query per component. The fastest of five builds is measured,
        // so a busy test machine doesn't decide it.
        var content = AtLimits();
        var page = Build(PackSourceDto.Own, null, content); // warm-up

        var fastest = Enumerable.Range(0, 5).Min(_ =>
        {
            var clock = Stopwatch.StartNew();
            Build(PackSourceDto.Own, null, content);
            return clock.ElapsedMilliseconds;
        });

        Assert.Equal((PackLimits.MaxPipelines, PackLimits.MaxAgents, PackLimits.MaxRules), (page.Pipelines.Count, page.Agents.Count, page.Rules.Count));
        Assert.All(page.Pipelines, p => Assert.Equal((0, PackLimits.MaxNodesPerPipeline), (p.Errors, p.Graph!.Nodes.Count(n => n.StageId is not null))));
        Assert.True(fastest < 500, $"The summary took {fastest} ms.");
    }
}

/// <summary>FR-626: the summary's timing test runs with no other test at the same time, so a busy machine doesn't
/// decide it.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class PackPageTiming
{
    public const string Name = "Pack page timing";
}
