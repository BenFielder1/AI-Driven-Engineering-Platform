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
    /// <c>text</c> string (a single string field is one item); none when the output isn't such an object. A dotted
    /// <paramref name="field"/> (<c>lessons.bull</c>) names a nested field when no top-level field has that exact name.</summary>
    internal static IEnumerable<string?> FeedbackItems(string? output, string field)
    {
        if (string.IsNullOrWhiteSpace(output))
        {
            return [];
        }

        try
        {
            using var doc = JsonDocument.Parse(output);
            if (Field(doc.RootElement, field) is not { } value)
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

    /// <summary>
    /// The field <paramref name="field"/> names in <paramref name="root"/>: a top-level property of that exact name, else
    /// (D-0.9.0-30, FR-421's <c>from: lessons.bull</c>) a dotted path through nested objects. <c>null</c> when it's absent.
    /// </summary>
    private static JsonElement? Field(JsonElement root, string field)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (root.TryGetProperty(field, out var exact))
        {
            return exact;
        }

        var current = root;
        foreach (var part in field.Split('.'))
        {
            if (part.Length == 0 || current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(part, out current))
            {
                return null;
            }
        }

        return current;
    }

    private static string? ItemText(JsonElement item) => item.ValueKind switch
    {
        JsonValueKind.String => item.GetString(),
        JsonValueKind.Object when item.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String => text.GetString(),
        _ => null,
    };
}
