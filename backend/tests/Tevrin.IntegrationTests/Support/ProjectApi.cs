using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Api.Features.Projects;
using Tevrin.Domain.Sdlc;
using Tevrin.Engine.Runtime.Pipelines;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.IntegrationTests.Support;

/// <summary>Helpers for the projects feature tests.</summary>
public static class ProjectApi
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A unique name prefix, so list assertions only see this test's projects.</summary>
    public static string UniqueName(string label = "proj") => $"{label}-{Guid.NewGuid():N}"[..Math.Min(label.Length + 13, 60)];

    public static async Task<ProjectDto> CreateAsync(HttpClient client, string? name = null, object? git = null, string idea = "Build a todo API.", string? initialVersion = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        var response = await client.PostAsJsonAsync(
            "/api/projects",
            new { name = name ?? UniqueName(), idea, git = git ?? new { provider = "local" }, initialVersion },
            Ct);
        return await ReadAsync<ProjectDto>(response, HttpStatusCode.Created);
    }

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        ArgumentNullException.ThrowIfNull(response);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(expected == response.StatusCode, $"Expected {(int)expected}, got {(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<T>(text, ApiSession.Json)!;
    }

    public static Task<HttpResponseMessage> PatchAsync(HttpClient client, string path, object body)
    {
        ArgumentNullException.ThrowIfNull(client);
        return client.PatchAsJsonAsync(path, body, Ct);
    }

    /// <summary>Runs <paramref name="action"/> against the factory's database.</summary>
    public static async Task<T> WithDbAsync<T>(WebApplicationFactory<Program> factory, Func<TevrinDbContext, Task<T>> action)
    {
        ArgumentNullException.ThrowIfNull(factory);
        ArgumentNullException.ThrowIfNull(action);
        await using var scope = factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<TevrinDbContext>());
    }

    public static async Task WithDbAsync(WebApplicationFactory<Program> factory, Func<TevrinDbContext, Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        await WithDbAsync(factory, async db =>
        {
            await action(db);
            return true;
        });
    }

    /// <summary>Adds <paramref name="userId"/> to the project with a role, directly in the database.</summary>
    public static Task AddMemberInDbAsync(WebApplicationFactory<Program> factory, Guid projectId, Guid userId, Tevrin.Domain.Access.ProjectRole role) =>
        WithDbAsync(factory, async db =>
        {
            db.ProjectMembers.Add(new Tevrin.Domain.Entities.ProjectMembership { ProjectId = projectId, UserId = userId, Role = role, CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync(Ct);
        });

    /// <summary>A project created by a fresh Owner, plus sessions for a Contributor, a Viewer and an outsider.</summary>
    public static async Task<ProjectFixture> FixtureAsync(WebApplicationFactory<Program> factory, object? git = null, string? initialVersion = null)
    {
        var owner = await ApiSession.RegisterAsync(factory);
        var project = await CreateAsync(owner.Client, git: git, initialVersion: initialVersion);
        var contributor = await ApiSession.RegisterAsync(factory);
        var viewer = await ApiSession.RegisterAsync(factory);
        var outsider = await ApiSession.RegisterAsync(factory);
        await AddMemberInDbAsync(factory, project.Id, contributor.User!.Id, Tevrin.Domain.Access.ProjectRole.Contributor);
        await AddMemberInDbAsync(factory, project.Id, viewer.User!.Id, Tevrin.Domain.Access.ProjectRole.Viewer);
        return new ProjectFixture(project, owner, contributor, viewer, outsider);
    }

    /// <summary>
    /// FR-441, FR-443 (1.0.0): an engine project bound to the pack <paramref name="packId"/>, created by a fresh Owner through
    /// <c>POST /api/engine-projects</c>, plus sessions for a Contributor, a Viewer and an outsider. Engine pipelines run
    /// only in an engine project of their pack. The official packs are seeded by the migration; a test pack gets its
    /// official <c>packs</c> row here.
    /// </summary>
    public static async Task<ProjectFixture> EngineFixtureAsync(WebApplicationFactory<Program> factory, string packId)
    {
        await EnsureOfficialPackAsync(factory, packId);
        var owner = await ApiSession.RegisterAsync(factory);
        var response = await owner.Client.PostAsJsonAsync(
            "/api/engine-projects",
            new { name = UniqueName(packId.Length > 20 ? packId[..20] : packId), source = new { type = "official", packId } },
            Ct);
        var project = await ReadAsync<ProjectDto>(response, HttpStatusCode.Created);
        var contributor = await ApiSession.RegisterAsync(factory);
        var viewer = await ApiSession.RegisterAsync(factory);
        var outsider = await ApiSession.RegisterAsync(factory);
        await AddMemberInDbAsync(factory, project.Id, contributor.User!.Id, Tevrin.Domain.Access.ProjectRole.Contributor);
        await AddMemberInDbAsync(factory, project.Id, viewer.User!.Id, Tevrin.Domain.Access.ProjectRole.Viewer);
        return new ProjectFixture(project, owner, contributor, viewer, outsider);
    }

    /// <summary>
    /// The SDLC definition's hash, stored if it isn't yet. Seeded run rows pin it only to satisfy the foreign key: an engine
    /// project has no SDLC run to borrow the hash from (FR-440).
    /// </summary>
    public static async Task<string> SdlcDefinitionHashAsync(WebApplicationFactory<Program> factory, TevrinDbContext db)
    {
        ArgumentNullException.ThrowIfNull(factory);
        Assert.True(factory.Services.GetRequiredService<PipelineRegistry>().TryGet(SdlcPack.PipelineId, out var sdlc));
        var now = DateTimeOffset.UtcNow;
        await StoredDefinitions.StoreAsync(db, sdlc, now, Ct);
        return StoredDefinitions.ToRecord(sdlc, now).Hash;
    }

    /// <summary>An official <c>packs</c> row whose slug is <paramref name="packId"/> (idempotent, safe in parallel).</summary>
    public static Task EnsureOfficialPackAsync(WebApplicationFactory<Program> factory, string packId) =>
        WithDbAsync(factory, db => db.Database.ExecuteSqlAsync(
            $"INSERT INTO packs (id, kind, slug, title, created_at) VALUES ({Guid.CreateVersion7()}, 'official', {packId}, {packId}, now()) ON CONFLICT DO NOTHING",
            Ct));
}

public sealed record ProjectFixture(ProjectDto Project, ApiSession Owner, ApiSession Contributor, ApiSession Viewer, ApiSession Outsider) : IDisposable
{
    public string Path => $"/api/projects/{Project.Id}";

    public void Dispose()
    {
        Owner.Dispose();
        Contributor.Dispose();
        Viewer.Dispose();
        Outsider.Dispose();
    }
}
