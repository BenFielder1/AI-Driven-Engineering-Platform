using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-515, FR-516 (1.0.0, §4.120): <c>compute: &lt;key&gt;</c> and <c>fetch: &lt;key&gt;</c> (and, FR-618 in 1.1.0,
/// <c>render: &lt;key&gt;</c>, a template rule writing the stage's Markdown or text output), where a handler is named (a handler
/// stage, a follow-up stage, <c>map</c>, <c>reduce</c>). In the model the reference is held in the handler slot
/// (<see cref="StageDefinition.Handler"/>, <see cref="MapDefinition.Handler"/>, <see cref="ReduceDefinition.Handler"/>) as
/// <c>compute:&lt;key&gt;</c> or <c>fetch:&lt;key&gt;</c>, which can't be a compiled handler's name (those are
/// <c>&lt;pack&gt;.&lt;name&gt;</c>), so the stage is a code stage and runs, waits, stores its output and records outcomes
/// exactly as a handler stage does. The canonical JSON writes it back as <c>compute: &lt;key&gt;</c> or
/// <c>fetch: &lt;key&gt;</c>, so a definition naming no rule hashes as before. Unlike a compiled handler's name, the same
/// rule may be named by several stages of one pipeline (§4.120): the run driver dispatches it by stage.
/// </summary>
public static class RuleHandlers
{
    /// <summary>The wire key of a computation reference.</summary>
    public const string ComputeKey = "compute";

    /// <summary>The wire key of a data source reference.</summary>
    public const string FetchKey = "fetch";

    /// <summary>FR-618 (1.1.0): the wire key of a template rule reference.</summary>
    public const string RenderKey = "render";

    /// <summary>FR-516: the most data source stages (<c>fetch:</c> references) one pipeline may hold.</summary>
    public const int MaxFetchStages = 10;

    /// <summary>The handler-slot name of a reference to rule <paramref name="key"/> of <paramref name="type"/>.</summary>
    public static string Name(UserPackRuleType type, string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return type switch
        {
            UserPackRuleType.Compute => ComputeKey + ":" + key,
            UserPackRuleType.Fetch => FetchKey + ":" + key,
            UserPackRuleType.Render => RenderKey + ":" + key,
            _ => throw new ArgumentOutOfRangeException(nameof(type), type, "Only compute, fetch and render rules are named where a handler is."),
        };
    }

    /// <summary>The rule a handler-slot name refers to, or <c>null</c> when it names a compiled handler.</summary>
    public static (UserPackRuleType Type, string Key)? Parse(string? handler)
    {
        if (handler is null)
        {
            return null;
        }

        if (handler.StartsWith(ComputeKey + ":", StringComparison.Ordinal))
        {
            return (UserPackRuleType.Compute, handler[(ComputeKey.Length + 1)..]);
        }

        if (handler.StartsWith(RenderKey + ":", StringComparison.Ordinal))
        {
            return (UserPackRuleType.Render, handler[(RenderKey.Length + 1)..]);
        }

        return handler.StartsWith(FetchKey + ":", StringComparison.Ordinal)
            ? (UserPackRuleType.Fetch, handler[(FetchKey.Length + 1)..])
            : null;
    }

    /// <summary>Whether <paramref name="handler"/> names a rule rather than a compiled handler.</summary>
    public static bool IsRule(string? handler) => Parse(handler) is not null;

    /// <summary>The wire key of <paramref name="type"/>'s reference (<c>compute</c>, <c>fetch</c> or <c>render</c>).</summary>
    public static string KeyOf(UserPackRuleType type) => type switch
    {
        UserPackRuleType.Fetch => FetchKey,
        UserPackRuleType.Render => RenderKey,
        _ => ComputeKey,
    };

    /// <summary>Every rule <paramref name="stage"/> names where a handler is, with its type, place and path: the stage's own,
    /// then its <c>map</c>'s, then its <c>reduce</c>'s.</summary>
    public static IEnumerable<(UserPackRuleType Type, string Rule, InputPlace Place, string Path)> Of(StageDefinition stage, string path)
    {
        ArgumentNullException.ThrowIfNull(stage);
        if (Parse(stage.Handler) is { } own)
        {
            yield return (own.Type, own.Key, InputPlace.Handler, $"{path}.{KeyOf(own.Type)}");
        }

        if (Parse(stage.Map?.Handler) is { } map)
        {
            yield return (map.Type, map.Key, InputPlace.MapHandler, $"{path}.map.{KeyOf(map.Type)}");
        }

        if (Parse(stage.Reduce?.Handler) is { } reduce)
        {
            yield return (reduce.Type, reduce.Key, InputPlace.ReduceHandler, $"{path}.reduce.{KeyOf(reduce.Type)}");
        }
    }
}
