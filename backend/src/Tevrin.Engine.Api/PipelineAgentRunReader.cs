using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Api.Hosting;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Runtime.Persistence;

namespace Tevrin.Engine.Api;

/// <summary>
/// FR-612 (1.1.0): a run's agent runs for the Agent runs page, replacing 1.0.0's <c>/api/projects/{id}/runs</c>. A run's
/// agent runs are those recorded on it; for a run with a subject (a Build project's release version) also those of its
/// project and subject recorded before runs were linked (no <c>pipeline_run_id</c>), as 1.0.0 listed them by release
/// version. The host adds what only it knows (<see cref="IAgentRunDetailsSource"/>). Reads never track entities, and the
/// list never loads inputs or outputs.
/// </summary>
public sealed class PipelineAgentRunReader(IEngineDbContext db, IAgentRunDetailsSource? details = null)
{
    /// <summary>Longest output text the detail returns.</summary>
    public const int MaxOutputLength = 200_000;

    /// <summary>The largest page.</summary>
    public const int MaxLimit = 100;

    public const int DefaultLimit = 20;

    /// <summary>Page <paramref name="page"/> (1-based) of the run's agent runs, newest first, of <paramref name="agent"/> only when given.</summary>
    public async Task<PipelineAgentRunPageDto> PageAsync(PipelineRun run, string? agent, int page, int limit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        var query = InRun(run);
        if (agent is not null)
        {
            query = query.Where(r => r.Agent == agent);
        }

        var total = await query.CountAsync(cancellationToken);
        var skip = (long)(page - 1) * limit;
        if (skip >= total)
        {
            return new PipelineAgentRunPageDto([], page, limit, total);
        }

        var rows = await query
            .OrderByDescending(r => r.CreatedAt)
            .ThenByDescending(r => r.Id)
            .Skip((int)skip)
            .Take(limit)
            .Select(r => new AgentRun
            {
                Id = r.Id,
                ProjectId = r.ProjectId,
                ReleaseVersionId = r.ReleaseVersionId,
                PipelineRunId = r.PipelineRunId,
                Agent = r.Agent,
                Stage = r.Stage,
                StepId = r.StepId,
                ContinuationOf = r.ContinuationOf,
                Provider = r.Provider,
                Model = r.Model,
                PromptVersion = r.PromptVersion,
                AgentKey = r.AgentKey,
                PresetId = r.PresetId,
                PresetVersion = r.PresetVersion,
                ToolCalls = r.ToolCalls,
                InputArtifacts = r.InputArtifacts,
                UserFeedback = r.UserFeedback,
                Status = r.Status,
                Attempts = r.Attempts,
                InputTokens = r.InputTokens,
                CachedInputTokens = r.CachedInputTokens,
                CacheWriteTokens = r.CacheWriteTokens,
                OutputTokens = r.OutputTokens,
                CostEstimate = r.CostEstimate,
                DurationMs = r.DurationMs,
                Error = r.Error,
                CreatedAt = r.CreatedAt,
                CompletedAt = r.CompletedAt,
                CredentialId = r.CredentialId,
            })
            .ToListAsync(cancellationToken);
        var extra = await DetailsAsync(rows, cancellationToken);
        return new PipelineAgentRunPageDto([.. rows.Select(r => ToDto(r, run.Id, extra.GetValueOrDefault(r.Id)))], page, limit, total);
    }

    /// <summary>One agent run of the run with its output, or <c>null</c> when the run has no such agent run.</summary>
    public async Task<PipelineAgentRunDetailDto?> FindAsync(PipelineRun run, Guid agentRunId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);

        // The rendered input (up to 1 MB, FR-297) isn't read: the detail shows the output.
        var row = await InRun(run).Where(r => r.Id == agentRunId)
            .Select(r => new AgentRun
            {
                Id = r.Id,
                ProjectId = r.ProjectId,
                ReleaseVersionId = r.ReleaseVersionId,
                PipelineRunId = r.PipelineRunId,
                Agent = r.Agent,
                Stage = r.Stage,
                StepId = r.StepId,
                ContinuationOf = r.ContinuationOf,
                Provider = r.Provider,
                Model = r.Model,
                PromptVersion = r.PromptVersion,
                AgentKey = r.AgentKey,
                PresetId = r.PresetId,
                PresetVersion = r.PresetVersion,
                ToolCalls = r.ToolCalls,
                InputArtifacts = r.InputArtifacts,
                UserFeedback = r.UserFeedback,
                Output = r.Output,
                Status = r.Status,
                Attempts = r.Attempts,
                InputTokens = r.InputTokens,
                CachedInputTokens = r.CachedInputTokens,
                CacheWriteTokens = r.CacheWriteTokens,
                OutputTokens = r.OutputTokens,
                CostEstimate = r.CostEstimate,
                DurationMs = r.DurationMs,
                Error = r.Error,
                CreatedAt = r.CreatedAt,
                CompletedAt = r.CompletedAt,
                CredentialId = r.CredentialId,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var extra = await DetailsAsync([row], cancellationToken);
        var output = AgentRunOutput.Read(row.Output);
        var text = output.Text;
        var truncated = text is { Length: > MaxOutputLength };
        return new PipelineAgentRunDetailDto(
            ToDto(row, run.Id, extra.GetValueOrDefault(row.Id)),
            truncated ? text![..MaxOutputLength] : text,
            truncated,
            AgentRunOutput.ToolCalls(row.ToolCalls),
            output.Warnings,
            output.Continuations,
            output.MaxOutputTokens);
    }

    private IQueryable<AgentRun> InRun(PipelineRun run)
    {
        var runId = run.Id;
        var runs = db.AgentRuns.AsNoTracking();
        if (run.SubjectId is not { } subject)
        {
            return runs.Where(r => r.PipelineRunId == runId);
        }

        var projectId = run.ProjectId;
        return runs.Where(r => r.PipelineRunId == runId
            || (r.PipelineRunId == null && r.ProjectId == projectId && r.ReleaseVersionId == subject));
    }

    private async Task<IReadOnlyDictionary<Guid, AgentRunHostDetails>> DetailsAsync(List<AgentRun> rows, CancellationToken cancellationToken) =>
        details is null || rows.Count == 0
            ? new Dictionary<Guid, AgentRunHostDetails>()
            : await details.DetailsAsync(rows, cancellationToken);

    internal static PipelineAgentRunDto ToDto(AgentRun r, Guid runId, AgentRunHostDetails? host)
    {
        host ??= AgentRunHostDetails.None;
        return new PipelineAgentRunDto(
            r.Id,
            runId,
            r.ReleaseVersionId,
            r.Agent,
            r.Stage,
            r.StepId,
            r.Provider,
            r.Model,
            r.PromptVersion,
            [.. r.InputArtifacts.Select(a => new PipelineAgentRunInputDto(a.Type, a.Version))],
            r.UserFeedback,
            r.Status,
            r.Attempts,
            r.InputTokens,
            r.OutputTokens,
            r.CostEstimate ?? 0m,
            r.DurationMs,
            r.Error,
            r.CreatedAt,
            r.CompletedAt,
            host.Checkpoint,
            r.AgentKey,
            r.PresetId,
            r.PresetVersion,
            AgentRunOutput.ToolCallCount(r.ToolCalls),
            host.CredentialLabel,
            host.LegacyAgentKey,
            AgentRunUsageDto.Of(r))
        {
            ContinuationOf = r.ContinuationOf,
        };
    }
}

/// <summary>
/// FR-612: reads an agent run's stored output envelope (<c>{ text, stopReason, warnings?, continuations?,
/// maxOutputTokens? }</c>, written by both runners) and its tool-call log (a JSON array of <c>{ tool, arguments, bytes,
/// truncated, error }</c>). A value that isn't an envelope is the text itself. Pure.
/// </summary>
public static class AgentRunOutput
{
    /// <summary>What an output envelope holds.</summary>
    public sealed record Envelope(string? Text, IReadOnlyList<string> Warnings, int? Continuations, int? MaxOutputTokens);

    public static Envelope Read(string? stored)
    {
        if (string.IsNullOrEmpty(stored) || stored[0] != '{')
        {
            return new Envelope(stored, [], null, null);
        }

        try
        {
            using var document = JsonDocument.Parse(stored);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String)
            {
                return new Envelope(stored, [], null, null);
            }

            IReadOnlyList<string> warnings = root.TryGetProperty("warnings", out var w) && w.ValueKind == JsonValueKind.Array
                ? [.. w.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()!)]
                : [];
            return new Envelope(text.GetString(), warnings, Int(root, "continuations"), Int(root, "maxOutputTokens"));
        }
        catch (JsonException)
        {
            return new Envelope(stored, [], null, null);
        }
    }

    /// <summary>FR-71: the number of entries in a tool-call JSON array (0 when it isn't one).</summary>
    public static int ToolCallCount(string? toolCalls)
    {
        if (string.IsNullOrWhiteSpace(toolCalls))
        {
            return 0;
        }

        try
        {
            using var document = JsonDocument.Parse(toolCalls);
            return document.RootElement.ValueKind == JsonValueKind.Array ? document.RootElement.GetArrayLength() : 0;
        }
        catch (JsonException)
        {
            return 0;
        }
    }

    /// <summary>FR-71: the tool calls of a tool-call JSON array; entries without a <c>tool</c> are skipped.</summary>
    public static IReadOnlyList<PipelineToolCallDto> ToolCalls(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            var calls = new List<PipelineToolCallDto>();
            foreach (var entry in document.RootElement.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.Object || !entry.TryGetProperty("tool", out var tool) || tool.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var arguments = entry.TryGetProperty("arguments", out var args) ? args.Clone() : EmptyObject();
                var bytes = entry.TryGetProperty("bytes", out var b) && b.ValueKind == JsonValueKind.Number && b.TryGetInt32(out var n) ? n : 0;
                var truncated = entry.TryGetProperty("truncated", out var t) && t.ValueKind == JsonValueKind.True;
                var error = entry.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.String ? e.GetString() : null;
                calls.Add(new PipelineToolCallDto(tool.GetString()!, arguments, bytes, truncated, error));
            }

            return calls;
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static JsonElement EmptyObject()
    {
        using var document = JsonDocument.Parse("{}");
        return document.RootElement.Clone();
    }

    private static int? Int(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;
}
