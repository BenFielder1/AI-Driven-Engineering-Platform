using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Tevrin.Engine.Domain.Agents;
using Tevrin.Engine.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Runtime.Runs;

public sealed partial class EngineRunDriver
{
    /// <summary>
    /// FR-351: after a stage with <c>writes_feedback</c> completes, one <c>stage</c> feedback entry for its agent key per
    /// item of the named field of its output (a string, or an object's <c>text</c>), linked to the run and the agent run
    /// that produced the output. FR-397: a list writes each agent's entries from its own field of the same output. Entry ids
    /// derive from the stage execution, so a redelivered job writes none twice. FR-354, FR-397: a follow-up reads its own
    /// labelled output (<paramref name="variant"/>).
    /// </summary>
    private async Task WriteFeedbackAsync(
        PipelineRun run,
        StageDefinition stage,
        StageExecution execution,
        PipelineDefinition definition,
        string? output,
        CancellationToken cancellationToken,
        string? variant = null)
    {
        if (stage.WritesFeedback.Count == 0)
        {
            return;
        }

        var artifact = stage.Output is { } key
            ? await db.Artifacts.AsNoTracking()
                .Where(a => a.PipelineRunId == run.Id && a.Type == key && a.Variant == variant)
                .OrderByDescending(a => a.Version)
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        var entries = new List<(Guid Id, string Agent, string Text)>();
        for (var w = 0; w < stage.WritesFeedback.Count; w++)
        {
            var writes = stage.WritesFeedback[w];
            var texts = FeedbackInjectionRules.Texts(FeedbackItems(artifact?.Content ?? output, writes.From));
            entries.AddRange(texts.Select((text, i) => (FeedbackEntryId(execution, w, i), writes.Agent, text)));
        }

        var ids = entries.Select(e => e.Id).ToList();
        var written = await db.AgentFeedback.AsNoTracking().Where(f => ids.Contains(f.Id)).Select(f => f.Id).ToListAsync(cancellationToken);
        if (entries.Count == 0 || written.Count == entries.Count)
        {
            return;
        }

        var now = time.GetUtcNow();
        for (var i = 0; i < entries.Count; i++)
        {
            if (written.Contains(entries[i].Id))
            {
                continue;
            }

            db.AgentFeedback.Add(new AgentFeedback
            {
                Id = entries[i].Id,
                PipelineId = definition.Pipeline,
                AgentKey = entries[i].Agent,
                ProjectId = run.ProjectId,
                Source = AgentFeedbackSource.Stage,
                Text = entries[i].Text,
                RunId = run.Id,
                AgentRunId = artifact?.AgentRunId,

                // Later items are newer by a microsecond, so newest-first lists them in reverse output order deterministically.
                CreatedAt = now.AddTicks(i * TimeSpan.TicksPerMicrosecond),
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>The id of item <paramref name="index"/> of <c>writes_feedback</c> entry <paramref name="writer"/>; the first
    /// entry keeps the 0.8.0 ids (<c>feedback/&lt;i&gt;</c>).</summary>
    private static Guid FeedbackEntryId(StageExecution execution, int writer, int index) =>
        AgentRunRules.RunId(execution.Id, writer == 0 ? $"feedback/{index}" : $"feedback/{writer}/{index}");

    /// <summary>The items of field <paramref name="field"/> of a JSON object output: each string, or each object's
    /// <c>text</c> string (a single string field is one item); none when the output isn't such an object.</summary>
    internal static IEnumerable<string?> FeedbackItems(string? output, string field)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(output);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty(field, out var value))
            {
                return [];
            }

            return value.ValueKind switch
            {
                JsonValueKind.String => [value.GetString()],
                JsonValueKind.Array => [.. value.EnumerateArray().Select(ItemText)],
                _ => [],
            };
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? ItemText(JsonElement item) => item.ValueKind switch
    {
        JsonValueKind.String => item.GetString(),
        JsonValueKind.Object when item.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String => text.GetString(),
        _ => null,
    };
}
