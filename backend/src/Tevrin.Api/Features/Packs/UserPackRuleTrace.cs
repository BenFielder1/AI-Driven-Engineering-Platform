using System.Text.Json;
using Tevrin.Engine.Domain.Rules;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-514 (1.0.0, M94): the rule tester's trace as returned. Each value is returned whole up to
/// <see cref="MaxValueBytes"/>, and one response returns at most <see cref="MaxTotalBytes"/> of values in all; a value past
/// either is <c>truncated</c> (its formula, path and error are still listed), so a response stays small whatever the rule.
/// </summary>
public static class UserPackRuleTrace
{
    /// <summary>The largest trace value returned whole.</summary>
    public const int MaxValueBytes = 16 * 1024;

    /// <summary>The most trace value bytes one response returns.</summary>
    public const int MaxTotalBytes = 1024 * 1024;

    public static IReadOnlyList<RuleTraceEntryDto> Of(IReadOnlyList<RuleTraceEntry> trace)
    {
        ArgumentNullException.ThrowIfNull(trace);
        var entries = new List<RuleTraceEntryDto>(trace.Count);
        var left = MaxTotalBytes;
        foreach (var entry in trace)
        {
            var (dto, bytes) = ToDto(entry, Math.Min(MaxValueBytes, left));
            left -= bytes;
            entries.Add(dto);
        }

        return entries;
    }

    private static (RuleTraceEntryDto Entry, int Bytes) ToDto(RuleTraceEntry t, int maxBytes)
    {
        JsonElement? value = null;
        var truncated = false;
        var size = 0;
        if (t.Value is { } formulaValue)
        {
            if (maxBytes > 0 && formulaValue.ToJsonBytes(maxBytes) is { } bytes)
            {
                using var document = JsonDocument.Parse(bytes);
                value = document.RootElement.Clone();
                size = bytes.Length;
            }
            else
            {
                truncated = true;
            }
        }

        var error = t.Error is { } e ? new RuleFormulaErrorDto(e.Code, e.Message, e.Position) : null;
        return (new RuleTraceEntryDto(t.Path, t.Item, t.Formula, value, truncated, error), size);
    }
}
