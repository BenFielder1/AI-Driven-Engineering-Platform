using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Domain.Graph;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Jobs;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Engine.Tests.Pipelines;
using Tevrin.Packs.Careers;
using Tevrin.Packs.Coach;
using Tevrin.Packs.Forecasting;
using Tevrin.Packs.Markets;
using Tevrin.Packs.Studio;

namespace Tevrin.Engine.Tests.Graph;

/// <summary>FR-449: the official definitions, the fixtures, a stable text form of a graph and its invariants.</summary>
internal static class GraphTestSupport
{
    /// <summary>Every official pipeline id.</summary>
    public static readonly string[] OfficialPipelines =
    [
        SdlcPack.PipelineId, CoachPack.PipelineId, CareersPack.ApplicationPipelineId, CareersPack.DigestPipelineId,
        StudioPack.PipelineId, ForecastingPack.ForecastPipelineId, ForecastingPack.CalibrationPipelineId, MarketsPack.PipelineId,
    ];

    /// <summary>Every fixture definition in <c>Fixtures/</c>.</summary>
    public static readonly string[] FixtureDefinitions =
    [
        "fixture-callsim.pipeline.yaml", "fixture-cv.pipeline.yaml", "fixture-editorial.pipeline.yaml", "fixture-factcheck.pipeline.yaml",
        "fixture-forecast.pipeline.yaml", "fixture-handler-output.pipeline.yaml", "fixture-linear.pipeline.yaml", "fixture-oncall.pipeline.yaml",
        "fixture-outcomes.pipeline.yaml", "fixture-parallel.pipeline.yaml", "fixture-postmortem.pipeline.yaml", "fixture-qa.pipeline.yaml",
        "fixture-recheck.pipeline.yaml", "fixture-review.pipeline.yaml", "fixture-scheduled.pipeline.yaml", "fixture-scored.pipeline.yaml",
        "fixture-trends.pipeline.yaml", "fixture-variants.pipeline.yaml", "fixture-veto.pipeline.yaml", "fixture-webhook.pipeline.yaml",
        "sdlc-sketch.pipeline.yaml",
    ];

    /// <summary>A fresh registry of the official packs (each call parses the definitions again).</summary>
    public static PipelineRegistry OfficialRegistry() =>
        new([new SdlcPack(), new CoachPack(), new CareersPack(), new StudioPack(), new ForecastingPack(), new MarketsPack()],
            [], Array.Empty<JobHandlerRegistration>());

    /// <summary>The official definition <paramref name="pipelineId"/>, loaded and validated.</summary>
    public static PipelineDefinition Official(string pipelineId)
    {
        Assert.True(OfficialRegistry().TryGet(pipelineId, out var loaded), pipelineId);
        return loaded.Definition!;
    }

    /// <summary>Parses <paramref name="yaml"/> (no parse errors).</summary>
    public static PipelineDefinition Parse(string yaml)
    {
        var result = PipelineDefinitionLoader.Parse(yaml);
        Assert.Empty(result.Errors);
        return result.Definition!;
    }

    public static DefinitionGraph Fixture(string name) => DefinitionGraph.From(Fixtures.Load(name));

    /// <summary>The id of the graph's completed end.</summary>
    public static string CompletedEnd(DefinitionGraph graph) =>
        graph.Nodes.Single(n => n.EndStatus == GenericRunStatus.Completed).Id;

    public static IReadOnlyList<string> EdgeIds(DefinitionGraph graph) => [.. graph.Edges.Select(e => e.Id)];

    /// <summary>Everything the graph says, one line per node, edge and group, in order.</summary>
    public static string Render(DefinitionGraph graph)
    {
        var nodes = graph.Nodes.Select(n => string.Join('|',
            "node", n.Id, n.Kind, n.Title, n.StageId, n.Group, n.Branch, n.Status, n.EndStatus, n.Start, n.FollowUp, n.Agent, n.Handler,
            n.Gate?.Type, n.Gate?.Approves, string.Join(',', n.Gate?.Modes ?? []), n.Gate?.Description, n.Stage?.Id));
        var edges = graph.Edges.Select(e => string.Join('|',
            "edge", e.Id, e.Label, e.MaxIterations?.Value, e.MaxIterations?.Setting));
        var groups = graph.Groups.Select(g => string.Join('|',
            "group", g.Id, g.Kind, g.Select, string.Join(';', g.Branches.Select(b => $"{b.Id}={b.Label}:{string.Join(',', b.NodeIds)}"))));
        return string.Join('\n', [.. nodes, .. edges, .. groups]);
    }

    /// <summary>
    /// FR-449 invariants: node and edge ids unique; every stage exactly once; no dangling edge; groups are nodes and hold
    /// their members; every node is reachable from a start stage (follow-ups through the completed end, members through
    /// their group).
    /// </summary>
    public static void AssertWellFormed(PipelineDefinition definition, DefinitionGraph graph)
    {
        var ids = graph.Nodes.Select(n => n.Id).ToList();
        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(graph.Edges.Count, graph.Edges.Select(e => e.Id).Distinct(StringComparer.Ordinal).Count());

        foreach (var stage in definition.AllStages)
        {
            var node = Assert.Single(graph.Nodes, n => n.Stage is not null && n.Id == stage.Id);
            Assert.Same(stage, node.Stage);
        }

        Assert.Equal(definition.AllStages.Count(), graph.Nodes.Count(n => n.Stage is not null));

        var known = ids.ToHashSet(StringComparer.Ordinal);
        foreach (var edge in graph.Edges)
        {
            Assert.True(known.Contains(edge.Source), $"{definition.Pipeline}: dangling source in {edge.Id}");
            Assert.True(known.Contains(edge.Target), $"{definition.Pipeline}: dangling target in {edge.Id}");
        }

        foreach (var group in graph.Groups)
        {
            Assert.Contains(group.Id, known);
            Assert.NotEmpty(group.Branches);
            Assert.All(group.Members, m => Assert.Equal(group.Id, graph.FindNode(m)!.Group));
        }

        Assert.All(graph.Nodes.Where(n => n.Group is not null), n => Assert.Contains(n.Id, graph.FindGroup(n.Group)!.Members));

        var reached = new HashSet<string>(definition.Start, StringComparer.Ordinal);
        var queue = new Queue<string>(reached);
        while (queue.TryDequeue(out var id))
        {
            var next = graph.EdgesFrom(id).Select(e => e.Target)
                .Concat(graph.FindGroup(id)?.Members ?? []);
            foreach (var target in next.Where(reached.Add))
            {
                queue.Enqueue(target);
            }
        }

        Assert.Equal([], ids.Where(id => !reached.Contains(id)).ToList());
    }
}
