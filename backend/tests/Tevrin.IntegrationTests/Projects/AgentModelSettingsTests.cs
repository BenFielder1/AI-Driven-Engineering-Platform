using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Tevrin.Api.Features.Projects;
using Tevrin.Domain.Common;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Projects;

/// <summary>
/// FR-606–FR-608, FR-610 (1.1.0, §4.132): a Build project's agents each on a provider and model of their own, the
/// connections per provider, the 1.1.x <c>modelsByAgent</c> compatibility, and the run starts refused when an agent's own
/// provider has no usable connection.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class AgentModelSettingsTests(TevrinApiFactory factory) : IDisposable
{
    private const string OpenAiKey = "sk-proj-agentModelsOpenAi-0001-a1b2";

    private readonly LlmStubHandler _anthropic = new();
    private readonly LlmStubHandler _openai = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private WebApplicationFactory<Program> App() => LlmStubs.App(factory, _anthropic, _openai);

    public void Dispose()
    {
        _anthropic.Dispose();
        _openai.Dispose();
    }

    [Fact]
    public async Task FR607_An_agent_on_another_provider_binds_its_connection_and_GET_lists_it()
    {
        var app = App();
        using var fixture = await ProjectApi.FixtureAsync(app);
        var openAi = await LlmStubs.CreateAsync(fixture.Owner.Client, "openai", OpenAiKey);

        var patched = await ProjectApi.ReadAsync<LlmSettingsDto>(await ProjectApi.PatchAsync(fixture.Owner.Client, $"{fixture.Path}/settings/llm", new
        {
            agents = new Dictionary<string, object?> { ["code_review"] = new { provider = "openai", model = "gpt-6.2-sol" }, ["spec_generator"] = null },
            connections = new[] { new { provider = "openai", credentialId = openAi.Id } },
        }));
        var read = await ProjectApi.ReadAsync<LlmSettingsDto>(await fixture.Viewer.Client.GetAsync(new Uri($"{fixture.Path}/settings/llm", UriKind.Relative), Ct));

        foreach (var settings in new[] { patched, read })
        {
            Assert.Equal(new AgentLlmChoiceDto { Provider = LlmProvider.Openai, Model = "gpt-6.2-sol" }, Assert.Single(settings.Agents).Value);
            Assert.Contains("code_review", settings.AgentKeys);
            var connection = settings.Connections.Single(c => c.Provider == LlmProvider.Openai);
            Assert.Equal((false, true, openAi.Id), (connection.IsDefault, connection.Configured, connection.Binding!.CredentialId));
            Assert.Equal(["code_review"], connection.UsedBy);
            Assert.Null(settings.ModelsByAgent.CodeReview); // not the default provider: not in the 1.1.x view
        }

        var stored = await ProjectApi.WithDbAsync(app, db => db.ProjectLlmConnections.AsNoTracking().SingleAsync(c => c.ProjectId == fixture.Project.Id, Ct));
        Assert.Equal((LlmProvider.Openai, openAi.Id), (stored.Provider, stored.CredentialId));
    }

    [Fact]
    public async Task FR607_An_agents_provider_is_bound_to_the_callers_newest_connection_when_none_is_sent()
    {
        var app = App();
        using var fixture = await ProjectApi.FixtureAsync(app);
        var openAi = await LlmStubs.CreateAsync(fixture.Owner.Client, "openai", OpenAiKey);

        var settings = await ProjectApi.ReadAsync<LlmSettingsDto>(await ProjectApi.PatchAsync(fixture.Owner.Client, $"{fixture.Path}/settings/llm", new
        {
            agents = new Dictionary<string, object?> { ["plan_generator"] = new { provider = "openai", model = "gpt-6.2-sol" } },
        }));

        Assert.Equal(openAi.Id, settings.Connections.Single(c => c.Provider == LlmProvider.Openai).Binding!.CredentialId);
    }

    [Fact]
    public async Task FR610_An_agent_on_a_provider_without_a_usable_connection_is_409_PROVIDER_NOT_CONFIGURED_naming_it()
    {
        using var fixture = await ProjectApi.FixtureAsync(App());

        var refused = await ProjectApi.PatchAsync(fixture.Owner.Client, $"{fixture.Path}/settings/llm", new
        {
            agents = new Dictionary<string, object?> { ["code_review"] = new { provider = "openai", model = "gpt-6.2-sol" } },
        });

        var body = await Problems.AssertAsync(refused, HttpStatusCode.Conflict, ErrorCodes.ProviderNotConfigured);
        Assert.Contains("Code review (OpenAI)", body.GetProperty("title").GetString(), StringComparison.Ordinal);
        var agent = Assert.Single(body.GetProperty("agents").EnumerateArray().ToList());
        Assert.Equal(("code_review", "openai", "gpt-6.2-sol"), (agent.GetProperty("agent").GetString(), agent.GetProperty("provider").GetString(), agent.GetProperty("model").GetString()));
    }

    [Theory]
    [InlineData("""{"agents":{"reviewer":{"provider":"fake","model":"fake-2"}}}""", "agents.reviewer")]
    [InlineData("""{"agents":{"code_review":{"provider":"fake","model":"  "}}}""", "agents.code_review.model")]
    public async Task FR607_Invalid_agent_choices_are_400_VALIDATION(string json, string field)
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);

        using var content = new StringContent(json, System.Text.Encoding.UTF8, "application/json");
        var response = await fixture.Owner.Client.PatchAsync(new Uri($"{fixture.Path}/settings/llm", UriKind.Relative), content, Ct);

        var body = await Problems.AssertAsync(response, HttpStatusCode.BadRequest, ErrorCodes.Validation);
        Assert.Contains(field, body.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR607_Only_an_Owner_sets_agent_choices()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);

        var response = await ProjectApi.PatchAsync(fixture.Contributor.Client, $"{fixture.Path}/settings/llm", new
        {
            agents = new Dictionary<string, object?> { ["code_review"] = new { provider = "fake", model = "fake-2" } },
        });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task FR607_modelsByAgent_is_still_accepted_and_maps_onto_the_default_provider()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        var provider = (await ProjectApi.ReadAsync<LlmSettingsDto>(await fixture.Owner.Client.GetAsync(new Uri($"{fixture.Path}/settings/llm", UriKind.Relative), Ct))).Provider;

        var settings = await ProjectApi.ReadAsync<LlmSettingsDto>(await ProjectApi.PatchAsync(fixture.Owner.Client, $"{fixture.Path}/settings/llm", new
        {
            modelsByAgent = new { codeGenerator = "fake-3" },
        }));

        Assert.Equal("fake-3", settings.ModelsByAgent.CodeGenerator);
        Assert.Equal(new AgentLlmChoiceDto { Provider = provider, Model = "fake-3" }, settings.Agents["code_generator"]);
    }

    [Fact]
    public async Task FR606_Agents_without_a_choice_follow_a_change_of_the_project_default()
    {
        using var fixture = await ProjectApi.FixtureAsync(factory);
        await ProjectApi.ReadAsync<LlmSettingsDto>(await ProjectApi.PatchAsync(fixture.Owner.Client, $"{fixture.Path}/settings/llm", new
        {
            agents = new Dictionary<string, object?> { ["code_review"] = new { provider = "fake", model = "fake-3" } },
        }));

        var switched = await ProjectApi.ReadAsync<LlmSettingsDto>(await ProjectApi.PatchAsync(fixture.Owner.Client, $"{fixture.Path}/settings/llm", new { provider = "ollama" }));

        Assert.Equal((LlmProvider.Ollama, "qwen2.5-coder"), (switched.Provider, switched.DefaultModel));
        Assert.Equal(new AgentLlmChoiceDto { Provider = LlmProvider.Fake, Model = "fake-3" }, Assert.Single(switched.Agents).Value);
    }

    [Fact]
    public async Task FR610_Starting_refinement_with_an_agent_on_an_unbound_provider_is_409_naming_the_agent_and_provider()
    {
        var app = App();
        using var fixture = await ProjectApi.FixtureAsync(app);
        var jobsBefore = await JobCountAsync(app, fixture.Project.Id);
        await ProjectApi.WithDbAsync(app, async db =>
        {
            var settings = await db.ProjectLlmSettings.SingleAsync(s => s.ProjectId == fixture.Project.Id, Ct);
            settings.ModelsByAgent = new Dictionary<string, LlmChoice> { ["idea_refinement"] = new(LlmProvider.Openai, "gpt-6.2-sol") };
            await db.SaveChangesAsync(Ct);
        });

        var response = await fixture.Contributor.Client.PostAsync(new Uri($"{fixture.Path}/refinement/run", UriKind.Relative), null, Ct);

        var body = await Problems.AssertAsync(response, HttpStatusCode.Conflict, ErrorCodes.ProviderNotConfigured);
        Assert.Contains("Idea refinement (OpenAI)", body.GetProperty("title").GetString(), StringComparison.Ordinal);
        Assert.Equal("idea_refinement", Assert.Single(body.GetProperty("agents").EnumerateArray().ToList()).GetProperty("agent").GetString());
        Assert.Equal(jobsBefore, await JobCountAsync(app, fixture.Project.Id)); // nothing queued
    }

    private static Task<int> JobCountAsync(WebApplicationFactory<Program> app, Guid projectId) =>
        ProjectApi.WithDbAsync(app, db => db.Jobs.AsNoTracking().CountAsync(j => j.ProjectId == projectId, Ct));

    [Fact]
    public async Task FR79_FR607_A_system_Admin_who_isnt_an_Owner_doesnt_bind_their_own_connection_for_an_agent()
    {
        var app = App();
        using var fixture = await ProjectApi.FixtureAsync(app);
        using var admin = await ApiSession.AdminAsync(app);
        await LlmStubs.CreateAsync(admin.Client, "openai", OpenAiKey);

        var refused = await ProjectApi.PatchAsync(admin.Client, $"{fixture.Path}/settings/llm", new
        {
            agents = new Dictionary<string, object?> { ["code_review"] = new { provider = "openai", model = "gpt-6.2-sol" } },
        });

        await Problems.AssertAsync(refused, HttpStatusCode.Conflict, ErrorCodes.ProviderNotConfigured);
        Assert.Equal(0, await ProjectApi.WithDbAsync(app, db => db.ProjectLlmConnections.AsNoTracking().CountAsync(c => c.ProjectId == fixture.Project.Id, Ct)));
    }

    [Fact]
    public async Task FR610_Starting_refinement_when_the_project_default_has_no_usable_connection_is_409_naming_the_agent()
    {
        var app = App();
        using var fixture = await ProjectApi.FixtureAsync(app);
        var jobsBefore = await JobCountAsync(app, fixture.Project.Id);
        await ProjectApi.WithDbAsync(app, db => db.ProjectLlmSettings.Where(s => s.ProjectId == fixture.Project.Id)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.Provider, LlmProvider.Anthropic).SetProperty(s => s.DefaultModel, "claude-opus-5-5").SetProperty(s => s.CredentialId, (Guid?)null), Ct));

        var response = await fixture.Contributor.Client.PostAsync(new Uri($"{fixture.Path}/refinement/run", UriKind.Relative), null, Ct);

        var body = await Problems.AssertAsync(response, HttpStatusCode.Conflict, ErrorCodes.ProviderNotConfigured);
        Assert.Contains("Idea refinement (Anthropic)", body.GetProperty("title").GetString(), StringComparison.Ordinal);
        Assert.Equal(jobsBefore, await JobCountAsync(app, fixture.Project.Id));
    }

    [Fact]
    public async Task FR608_An_engine_project_has_no_Build_agents_list()
    {
        using var fixture = await ProjectApi.EngineFixtureAsync(factory, "coach");

        var settings = await ProjectApi.ReadAsync<LlmSettingsDto>(await fixture.Owner.Client.GetAsync(new Uri($"{fixture.Path}/settings/llm", UriKind.Relative), Ct));
        var refused = await ProjectApi.PatchAsync(fixture.Owner.Client, $"{fixture.Path}/settings/llm", new
        {
            agents = new Dictionary<string, object?> { ["code_review"] = new { provider = "fake", model = "fake-2" } },
        });

        Assert.Empty(settings.AgentKeys);
        Assert.Empty(settings.Agents);
        await Problems.AssertAsync(refused, HttpStatusCode.BadRequest, ErrorCodes.Validation);
    }
}
