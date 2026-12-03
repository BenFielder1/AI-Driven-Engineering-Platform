using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Tests.Pipelines;

/// <summary>FR-443, §4.101 (1.0.0): which pipelines may run on which kinds of project.</summary>
public sealed class ProjectKindRulesTests
{
    private const string Sdlc = "sdlc";

    private static readonly ProjectPackBinding SdlcProject = new(ProjectKind.Sdlc, null);

    private static readonly ProjectPackBinding CoachProject = new(ProjectKind.Engine, "coach");

    [Fact]
    public void FR443_the_SDLC_pipeline_runs_on_an_SDLC_project() =>
        Assert.True(ProjectKindRules.MayRun(SdlcProject, Sdlc, Sdlc));

    [Fact]
    public void FR443_4_101_impulse_coach_on_an_SDLC_project_is_a_mismatch()
    {
        Assert.False(ProjectKindRules.MayRun(SdlcProject, "coach", Sdlc));
        Assert.Equal(EngineErrorCodes.ProjectKindMismatch, ProjectKindRules.Check(SdlcProject, "coach", Sdlc)?.Code);
    }

    [Fact]
    public void FR443_4_101_the_SDLC_pipeline_on_an_engine_project_is_a_mismatch() =>
        Assert.Equal(EngineErrorCodes.ProjectKindMismatch, ProjectKindRules.Check(CoachProject, Sdlc, Sdlc)?.Code);

    [Fact]
    public void FR443_4_101_job_application_on_an_engine_project_bound_to_coach_is_a_mismatch() =>
        Assert.False(ProjectKindRules.MayRun(CoachProject, "careers", Sdlc));

    [Fact]
    public void FR443_a_pipeline_of_the_engine_projects_own_pack_runs() =>
        Assert.Null(ProjectKindRules.Check(CoachProject, "coach", Sdlc));

    [Fact]
    public void FR443_an_app_project_runs_only_its_packs_pipelines()
    {
        var app = new ProjectPackBinding(ProjectKind.App, "careers");

        Assert.True(ProjectKindRules.MayRun(app, "careers", Sdlc));
        Assert.False(ProjectKindRules.MayRun(app, "coach", Sdlc));
        Assert.False(ProjectKindRules.MayRun(app, Sdlc, Sdlc));
    }

    [Fact]
    public void FR443_an_engine_project_without_a_pack_runs_nothing() =>
        Assert.False(ProjectKindRules.MayRun(new ProjectPackBinding(ProjectKind.Engine, null), "coach", Sdlc));

    [Fact]
    public void FR443_an_engine_project_bound_to_the_SDLC_pack_still_refuses_the_SDLC_pipeline() =>
        Assert.False(ProjectKindRules.MayRun(new ProjectPackBinding(ProjectKind.Engine, Sdlc), Sdlc, Sdlc));

    [Fact]
    public void FR443_the_mismatch_carries_the_error_tables_copy()
    {
        var error = ProjectKindRules.Mismatch();

        Assert.Equal("PROJECT_KIND_MISMATCH", error.Code);
        Assert.Equal("This pipeline can't run in this project.", error.Message);
    }
}
