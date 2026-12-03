using Tevrin.Domain.Projects;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.UnitTests.Projects;

/// <summary>FR-441, FR-451 (1.0.0): the official pack catalogue, and FR-445: a project's pending-gate count.</summary>
public sealed class OfficialPackCatalogTests
{
    private static readonly PackCatalogRow Coach = new(Guid.CreateVersion7(), "coach", "Impulse coaching");
    private static readonly PackCatalogRow Careers = new(Guid.CreateVersion7(), "careers", "Job applications");

    [Fact]
    public void FR441_each_pack_lists_the_pipelines_it_registers_in_registry_order_ordered_by_title()
    {
        var catalog = OfficialPackCatalog.Build(
            [Careers, Coach],
            [
                new RegisteredPipeline("careers", "job-application", "Job application"),
                new RegisteredPipeline("coach", "impulse-coach", "Impulse coaching"),
                new RegisteredPipeline("careers", "job-digest", "Job digest"),
            ],
            "sdlc");

        Assert.Equal(["coach", "careers"], catalog.Select(p => p.Slug));
        Assert.Equal(["job-application", "job-digest"], catalog[1].Pipelines.Select(p => p.PipelineId));
        Assert.Equal((Coach.Id, "Impulse coaching"), (catalog[0].Id, catalog[0].Title));
    }

    [Fact]
    public void FR441_the_SDLC_pack_and_its_pipeline_are_never_offered()
    {
        var catalog = OfficialPackCatalog.Build(
            [Coach, new PackCatalogRow(Guid.CreateVersion7(), "sdlc", "SDLC")],
            [new RegisteredPipeline("sdlc", "sdlc", "SDLC"), new RegisteredPipeline("coach", "impulse-coach", "Impulse coaching")],
            "sdlc");

        var only = Assert.Single(catalog);
        Assert.Equal("coach", only.Slug);
        Assert.DoesNotContain(only.Pipelines, p => p.PackId == "sdlc");
    }

    [Fact]
    public void FR441_a_pack_no_registered_pack_matches_is_listed_without_pipelines_and_ids_match_case_insensitively()
    {
        var catalog = OfficialPackCatalog.Build(
            [Coach, Careers],
            [new RegisteredPipeline("COACH", "impulse-coach", "Impulse coaching")],
            "sdlc");

        Assert.Single(catalog.Single(p => p.Slug == "coach").Pipelines);
        Assert.Empty(catalog.Single(p => p.Slug == "careers").Pipelines);
        Assert.Empty(OfficialPackCatalog.Build([], [new RegisteredPipeline("coach", "impulse-coach", "x")], "sdlc"));
    }

    [Fact]
    public void FR445_an_SDLC_project_counts_its_release_version_gates_and_an_engine_project_its_run_gates()
    {
        var id = Guid.CreateVersion7();
        PendingGateGroup[] groups =
        [
            new(id, OnReleaseVersion: true, OnPipelineRun: true, 2),
            new(id, OnReleaseVersion: true, OnPipelineRun: false, 1),
            new(id, OnReleaseVersion: false, OnPipelineRun: true, 4),
        ];

        Assert.Equal(3, ProjectPendingGates.Count(ProjectKind.Sdlc, groups));
        Assert.Equal(6, ProjectPendingGates.Count(ProjectKind.Engine, groups));
        Assert.Equal(0, ProjectPendingGates.Count(ProjectKind.Engine, []));
    }
}
