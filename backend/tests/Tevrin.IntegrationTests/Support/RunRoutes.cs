using System.Net.Http.Json;
using Tevrin.Engine.Api;

namespace Tevrin.IntegrationTests.Support;

/// <summary>
/// FR-611, FR-612 (1.1.0): a Build project's gates and agent runs are read and decided through the run routes
/// (<c>/api/pipeline-runs/{runId}/…</c>); 1.0.0's <c>/api/projects/{id}/gates</c> and <c>/runs</c> are gone. These find the
/// run with the caller's own client, as the web app does: a caller who can't see the project finds no run, and its request
/// goes to an unknown run (404, or 401 when signed out), as the project routes answered.
/// </summary>
public static class RunRoutes
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The project's runs, newest first; empty when the caller can't see them.</summary>
    public static async Task<IReadOnlyList<PipelineRunDto>> RunsAsync(HttpClient client, Guid projectId)
    {
        ArgumentNullException.ThrowIfNull(client);
        using var response = await client.GetAsync(new Uri($"/api/projects/{projectId}/pipeline-runs", UriKind.Relative), Ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<List<PipelineRunDto>>(ApiSession.Json, Ct) ?? []
            : [];
    }

    /// <summary>
    /// The run of release version <paramref name="releaseVersionId"/>, else the project's newest release-version (SDLC) run
    /// (as 1.0.0's default scope), else its newest run; <see cref="Guid.Empty"/> when there is none.
    /// </summary>
    public static async Task<Guid> RunIdAsync(HttpClient client, Guid projectId, Guid? releaseVersionId = null)
    {
        var runs = await RunsAsync(client, projectId);
        var run = releaseVersionId is { } version
            ? runs.FirstOrDefault(r => r.SubjectId == version)
            : runs.FirstOrDefault(r => r.SubjectId is not null) ?? (runs.Count > 0 ? runs[0] : null);
        return run?.Id ?? Guid.Empty;
    }

    /// <summary>The run holding gate <paramref name="gateId"/>, else the newest run, else <see cref="Guid.Empty"/>.</summary>
    public static async Task<Guid> RunOfGateAsync(HttpClient client, Guid projectId, Guid gateId)
    {
        var runs = await RunsAsync(client, projectId);
        foreach (var run in runs)
        {
            using var response = await client.GetAsync(new Uri($"/api/pipeline-runs/{run.Id}/gates", UriKind.Relative), Ct);
            if (response.IsSuccessStatusCode
                && (await response.Content.ReadFromJsonAsync<List<PipelineGateDto>>(ApiSession.Json, Ct) ?? []).Any(g => g.Id == gateId))
            {
                return run.Id;
            }
        }

        return runs.Count > 0 ? runs[0].Id : Guid.Empty;
    }

    /// <summary>GET the gates of the project's run (<see cref="RunIdAsync"/>), with <paramref name="query"/> (e.g. <c>status=pending</c>).</summary>
    public static async Task<HttpResponseMessage> GatesAsync(HttpClient client, Guid projectId, string? query = null, Guid? releaseVersionId = null)
    {
        var runId = await RunIdAsync(client, projectId, releaseVersionId);
        return await client.GetAsync(new Uri($"/api/pipeline-runs/{runId}/gates{(query is null ? string.Empty : "?" + query)}", UriKind.Relative), Ct);
    }

    /// <summary>POST <paramref name="action"/> (<c>approve</c> or <c>reject</c>) to gate <paramref name="gateId"/> of its run.</summary>
    public static async Task<HttpResponseMessage> DecideAsync(HttpClient client, Guid projectId, Guid gateId, string action, object? body = null)
    {
        var runId = await RunOfGateAsync(client, projectId, gateId);
        return await client.PostAsJsonAsync($"/api/pipeline-runs/{runId}/gates/{gateId}/{action}", body ?? new { }, Ct);
    }

    /// <summary>GET the agent runs of the project's run (<see cref="RunIdAsync"/>), with <paramref name="query"/>.</summary>
    public static async Task<HttpResponseMessage> AgentRunsAsync(HttpClient client, Guid projectId, string? query = null, Guid? releaseVersionId = null)
    {
        var runId = await RunIdAsync(client, projectId, releaseVersionId);
        return await client.GetAsync(new Uri($"/api/pipeline-runs/{runId}/agent-runs{(query is null ? string.Empty : "?" + query)}", UriKind.Relative), Ct);
    }

    /// <summary>GET agent run <paramref name="agentRunId"/> of the project's run of its release version (newest run first).</summary>
    public static async Task<HttpResponseMessage> AgentRunAsync(HttpClient client, Guid projectId, Guid agentRunId)
    {
        var runs = await RunsAsync(client, projectId);
        foreach (var run in runs)
        {
            var response = await client.GetAsync(new Uri($"/api/pipeline-runs/{run.Id}/agent-runs/{agentRunId}", UriKind.Relative), Ct);
            if (response.IsSuccessStatusCode || run == runs[^1])
            {
                return response;
            }

            response.Dispose();
        }

        return await client.GetAsync(new Uri($"/api/pipeline-runs/{Guid.Empty}/agent-runs/{agentRunId}", UriKind.Relative), Ct);
    }
}
