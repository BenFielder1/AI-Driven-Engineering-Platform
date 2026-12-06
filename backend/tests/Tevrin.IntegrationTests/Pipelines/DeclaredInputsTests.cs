using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Engine.Api;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Pipelines;

/// <summary>FR-509 (M93b): the engine tests' <c>fixture-inputs</c> pack, whose guards and handlers read only their declared
/// inputs.</summary>
public sealed class FixtureInputsPack : IPipelinePack
{
    public const string PipelineId = "fixture-inputs";
    public const string PostingTitledGuard = "fixture-inputs.posting-titled";
    public const string ProfileVetoGuard = "fixture-inputs.profile-veto";
    public const string ScreenHandler = "fixture-inputs.screen";
    public const string SummariseHandler = "fixture-inputs.summarise";

    public string Id => PipelineId;

    public void Register(IPackRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddDefinition(PipelineId + ".pipeline.yaml",
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Pipelines", "Fixtures", PipelineId + ".pipeline.yaml")));
        registry.AddGuard(PostingTitledGuard);
        registry.AddGuard(ProfileVetoGuard);
        registry.AddStageHandler(ScreenHandler);
        registry.AddStageHandler(SummariseHandler);
    }
}

/// <summary>Every declared inputs object a <c>fixture-inputs</c> guard or handler received, by its name.</summary>
public sealed class DeclaredInputsLog
{
    public ConcurrentQueue<(string Name, JsonElement Inputs)> Seen { get; } = new();

    public JsonElement Of(string name) => Assert.Single(Seen, s => s.Name == name).Inputs;
}

internal static class InputText
{
    public static string? Of(JsonElement value, string property) =>
        value.ValueKind == JsonValueKind.Object && value.TryGetProperty(property, out var text) && text.ValueKind == JsonValueKind.String
            ? text.GetString()
            : null;
}

public sealed class PostingTitledInputsGuard(DeclaredInputsLog log) : IGuard
{
    public Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var inputs = context.Facts.Get<DeclaredInputsFact>()!.Values;
        log.Seen.Enqueue((FixtureInputsPack.PostingTitledGuard, inputs));
        return Task.FromResult(InputText.Of(inputs.GetProperty("posting"), "title") is { Length: > 0 } ? GuardResult.Pass : GuardResult.Fail("the posting has no title"));
    }
}

public sealed class ProfileVetoInputsGuard(DeclaredInputsLog log) : IGuard
{
    public Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var inputs = context.Facts.Get<DeclaredInputsFact>()!.Values;
        log.Seen.Enqueue((FixtureInputsPack.ProfileVetoGuard, inputs));
        var title = InputText.Of(inputs.GetProperty("screening"), "title");
        var excluded = inputs.GetProperty("profile") is { ValueKind: JsonValueKind.Object } profile && profile.TryGetProperty("excluded", out var list)
            ? list.EnumerateArray().Select(e => e.GetString()).ToList()
            : [];
        return Task.FromResult(excluded.Contains(title) ? GuardResult.Fail($"'{title}' is excluded by the profile") : GuardResult.Pass);
    }
}

public sealed class ScreenInputsHandler(DeclaredInputsLog log) : IStageHandler
{
    public Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var inputs = context.Facts.Get<DeclaredInputsFact>()!.Values;
        log.Seen.Enqueue((FixtureInputsPack.ScreenHandler, inputs));
        var output = JsonSerializer.Serialize(new { title = InputText.Of(inputs.GetProperty("posting"), "title") });
        return Task.FromResult(new StageHandlerResult(StageHandlerOutcome.Completed) { Output = output });
    }
}

public sealed class SummariseInputsHandler(DeclaredInputsLog log) : IStageHandler
{
    public Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var inputs = context.Facts.Get<DeclaredInputsFact>()!.Values;
        log.Seen.Enqueue((FixtureInputsPack.SummariseHandler, inputs));
        var output = $"{inputs.GetProperty("screenings").GetArrayLength()} screenings, {inputs.GetProperty("warnings").GetArrayLength()} warnings";
        return Task.FromResult(new StageHandlerResult(StageHandlerOutcome.Completed) { Output = output });
    }
}

/// <summary>
/// FR-509 (M93b) through the run driver on <c>fixture-inputs</c>: the <c>requires</c> guard, the handler stage, its
/// <c>veto</c> and the next handler each get their declared inputs, with the pinned search profile (not one locked after
/// the run started) and the screening the veto checks.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class DeclaredInputsTests(TevrinApiFactory factory)
{
    private static readonly object CafesProfile = new { name = "cafes", excluded = new[] { "Barista" } };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static WebApplicationFactory<Program> App(TevrinApiFactory api, DeclaredInputsLog log) =>
        api.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddPipelinePack(new FixtureInputsPack());
            s.AddSingleton(log);
            s.AddPipelineGuard<PostingTitledInputsGuard>(FixtureInputsPack.PostingTitledGuard);
            s.AddPipelineGuard<ProfileVetoInputsGuard>(FixtureInputsPack.ProfileVetoGuard);
            s.AddPipelineStageHandler<ScreenInputsHandler>(FixtureInputsPack.ScreenHandler);
            s.AddPipelineStageHandler<SummariseInputsHandler>(FixtureInputsPack.SummariseHandler);
        }));

    /// <summary>Locks <paramref name="profile"/> as the project's search profile, starts a run on <paramref name="title"/>
    /// and drives it.</summary>
    private static async Task<Guid> StartAsync(WebApplicationFactory<Program> app, ProjectFixture fixture, object profile, string title)
    {
        var path = $"{fixture.Path}/pipelines/{FixtureInputsPack.PipelineId}/artifacts/fixture_profile/versions";
        var added = await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(path, new { content = profile }, Ct), HttpStatusCode.Created);
        await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(await fixture.Owner.Client.PostAsync($"{path}/{added.Version}/lock", null, Ct));
        var run = await ProjectApi.ReadAsync<PipelineRunDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                $"{fixture.Path}/pipeline-runs",
                new { pipelineId = FixtureInputsPack.PipelineId, approvalMode = "advisory", inputs = new { posting = new { title } } },
                Ct),
            HttpStatusCode.Created);

        // A newer profile locked after the start: the run still reads the version it pinned.
        var newer = await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(path, new { content = new { name = "newer", excluded = Array.Empty<string>() } }, Ct),
            HttpStatusCode.Created);
        await ProjectApi.ReadAsync<PipelineArtifactVersionDto>(await fixture.Owner.Client.PostAsync($"{path}/{newer.Version}/lock", null, Ct));

        await FixtureLinearApp.DriveAsync(app, fixture.Project.Id);
        return run.Id;
    }

    private static Task<PipelineRun> RunAsync(WebApplicationFactory<Program> app, Guid runId) =>
        ProjectApi.WithDbAsync(app, db => db.PipelineRuns.AsNoTracking().SingleAsync(r => r.Id == runId, Ct));

    [Fact]
    public async Task FR509_the_handler_and_the_veto_receive_the_pinned_profile_and_the_veto_its_output()
    {
        var log = new DeclaredInputsLog();
        await using var app = App(factory, log);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, FixtureInputsPack.PipelineId);

        var runId = await StartAsync(app, fixture, CafesProfile, "Barista");

        var run = await RunAsync(app, runId);
        Assert.Equal((GenericRunStatus.Completed, "vetoed"), (run.Status, run.Outcome));
        Assert.Equal("Barista", InputText.Of(log.Of(FixtureInputsPack.PostingTitledGuard).GetProperty("posting"), "title"));
        var screened = log.Of(FixtureInputsPack.ScreenHandler);
        Assert.Equal("cafes", InputText.Of(screened.GetProperty("profile"), "name"));
        Assert.Equal(runId.ToString(), screened.GetProperty("run").GetProperty("id").GetString());
        Assert.Equal(JsonValueKind.Array, screened.GetProperty("earlier").ValueKind);
        var vetoed = log.Of(FixtureInputsPack.ProfileVetoGuard);
        Assert.Equal(("cafes", "Barista"), (InputText.Of(vetoed.GetProperty("profile"), "name"), InputText.Of(vetoed.GetProperty("screening"), "title")));
        var execution = await ProjectApi.WithDbAsync(app, db => db.StageExecutions.AsNoTracking().SingleAsync(e => e.PipelineRunId == runId && e.StageId == "screen", Ct));
        Assert.Equal([$"{FixtureInputsPack.ProfileVetoGuard}: 'Barista' is excluded by the profile"], JsonSerializer.Deserialize<string[]>(execution.VetoFindings!)!);
    }

    [Fact]
    public async Task FR509_a_handler_reads_every_version_and_the_warnings_of_the_current_one()
    {
        var log = new DeclaredInputsLog();
        await using var app = App(factory, log);
        using var fixture = await ProjectApi.EngineFixtureAsync(app, FixtureInputsPack.PipelineId);

        var runId = await StartAsync(app, fixture, CafesProfile, "Chef");

        Assert.Equal(GenericRunStatus.Completed, (await RunAsync(app, runId)).Status);
        var summarised = log.Of(FixtureInputsPack.SummariseHandler);
        Assert.Equal(1, summarised.GetProperty("screenings").GetArrayLength());
        Assert.Equal("Chef", InputText.Of(summarised.GetProperty("screenings")[0].GetProperty("content"), "title"));
        Assert.Equal(0, summarised.GetProperty("warnings").GetArrayLength());
        var summary = await ProjectApi.WithDbAsync(app, db => db.Artifacts.AsNoTracking().SingleAsync(a => a.PipelineRunId == runId && a.Type == "summary", Ct));
        Assert.Equal("1 screenings, 0 warnings", summary.Content);
    }
}
