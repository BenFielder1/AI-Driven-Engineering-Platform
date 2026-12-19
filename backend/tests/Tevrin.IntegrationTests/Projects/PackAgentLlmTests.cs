using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Packs;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Llm;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Infrastructure.Llm;
using Tevrin.IntegrationTests.Support;

namespace Tevrin.IntegrationTests.Projects;

/// <summary>
/// FR-609 (1.1.0): a pack agent's <c>llm</c> (provider and model) on the pack editor, and §4.132 rule 3 for an installed
/// pack's agent on a provider whose bound key offers the model.
/// </summary>
[Collection(ApiTestGroup.Name)]
public sealed class PackAgentLlmTests(TevrinApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string AgentsPath(ProjectFixture fixture) => $"{UserPackApi.PackPath(fixture)}/agents";

    [Fact]
    public async Task FR609_An_agents_llm_is_saved_and_an_update_without_it_keeps_it()
    {
        using var fixture = await UserPackApi.BlankFixtureAsync(factory);
        var created = await ProjectApi.ReadAsync<PackAgentDto>(
            await fixture.Contributor.Client.PostAsJsonAsync(
                AgentsPath(fixture), new { key = "writer", title = "Writer", prompt = "Write.", llm = new { provider = "fake", model = "fake-2" } }, Ct),
            HttpStatusCode.Created);

        var kept = await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Contributor.Client.PutAsJsonAsync(
            $"{AgentsPath(fixture)}/writer", new { title = "Writer 2", prompt = "Write.", version = created.Version }, Ct));
        var cleared = await ProjectApi.ReadAsync<PackAgentDto>(await fixture.Contributor.Client.PutAsJsonAsync(
            $"{AgentsPath(fixture)}/writer", new { title = "Writer 2", prompt = "Write.", version = kept.Version, useProjectDefault = true }, Ct));

        Assert.Equal(("fake-2", LlmProvider.Fake), (created.Llm!.Model, created.Llm.Provider));
        Assert.Equal(("Writer 2", "fake-2", LlmProvider.Fake), (kept.Title, kept.Llm!.Model, kept.Llm.Provider));
        Assert.Equal(((string?)null, (Tevrin.Api.Features.Projects.AgentLlmChoiceDto?)null), (cleared.Model, cleared.Llm));
    }

    [Fact]
    public async Task FR609_An_agents_llm_on_a_disabled_provider_is_400_LLM_PROVIDER_UNAVAILABLE()
    {
        var app = factory.WithWebHostBuilder(b => b.UseSetting("Llm:Providers:Xai:Enabled", "false"));
        using var fixture = await UserPackApi.BlankFixtureAsync(app);

        var response = await fixture.Contributor.Client.PostAsJsonAsync(
            AgentsPath(fixture), new { key = "writer", title = "Writer", prompt = "Write.", llm = new { provider = "xai", model = "grok-4.7" } }, Ct);

        await Problems.AssertAsync(response, HttpStatusCode.BadRequest, ErrorCodes.LlmProviderUnavailable);
    }

    [Fact]
    public async Task FR609_4_132_rule_3_An_installed_pack_agent_on_OpenRouter_runs_on_OpenRouter_when_the_key_lists_the_model()
    {
        using var fixture = await ProjectApi.EngineFixtureAsync(factory, "coach");
        var credentialId = await AddConnectionAsync(factory, fixture, LlmProvider.Openrouter);
        await using var scope = factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<LlmModelListCache>().Set(credentialId, [new ProviderListedModel("vendor/listed-model")]);
        var resolver = scope.ServiceProvider.GetRequiredService<ILlmResolver>();

        var listed = await resolver.ResolveAsync(fixture.Project.Id, "coach", new Tevrin.Engine.Domain.Agents.LlmChoice(LlmProvider.Openrouter, "vendor/listed-model"), Ct);
        var unlisted = await resolver.ResolveAsync(fixture.Project.Id, "coach", new Tevrin.Engine.Domain.Agents.LlmChoice(LlmProvider.Openrouter, "vendor/other-model"), Ct);

        Assert.Equal((LlmProvider.Openrouter, "vendor/listed-model", credentialId), (listed.Provider, listed.Model, listed.CredentialId));
        Assert.NotEqual(LlmProvider.Openrouter, unlisted.Provider); // the list says the key doesn't offer it: the project default
    }

    /// <summary>A connection of the project's Owner for <paramref name="provider"/>, bound to the project (FR-607).</summary>
    private static async Task<Guid> AddConnectionAsync(WebApplicationFactory<Program> app, ProjectFixture fixture, LlmProvider provider)
    {
        var credential = new LlmCredential
        {
            UserId = fixture.Owner.User!.Id,
            Provider = provider,
            Label = "Work",
            SecretEncrypted = app.Services.GetRequiredService<Tevrin.Engine.Runtime.Security.ISecretProtector>().Protect("sk-or-v1-packAgentLlm-0001"),
            Status = LlmCredentialStatus.Valid,
            CreatedAt = DateTimeOffset.UtcNow,
        };
        await ProjectApi.WithDbAsync(app, async db =>
        {
            db.LlmCredentials.Add(credential);
            db.ProjectLlmConnections.Add(new ProjectLlmConnection { ProjectId = fixture.Project.Id, Provider = provider, CredentialId = credential.Id, BoundByUserId = fixture.Owner.User.Id });
            await db.SaveChangesAsync(Ct);
        });
        return credential.Id;
    }
}
