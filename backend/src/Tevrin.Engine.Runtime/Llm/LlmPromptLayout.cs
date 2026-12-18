using System.Security.Cryptography;
using System.Text;

namespace Tevrin.Engine.Runtime.Llm;

/// <summary>
/// FR-604, §4.134: the stable parts of a prompt. <see cref="System"/> is part 2 (role, rules, stack skills);
/// <see cref="Project"/> (part 3: material the same for every step) and <see cref="Stage"/> (part 4: the step's or stage's
/// own material) follow it as further system blocks. <see cref="Material"/> holds parts 3 and 4 as the first user message
/// instead, for prompts whose text and order a golden file freezes (they only get cache markers). Nothing here may hold a
/// time, counter or remaining limit: those go only in the newest message.
/// </summary>
public sealed record LlmPromptParts(string System)
{
    public string? Project { get; init; }

    public string? Stage { get; init; }

    public string? Material { get; init; }
}

/// <summary>
/// FR-604, §4.134: lays a request out so its stable part comes first and is byte-identical on every turn: (1) tools in a
/// fixed order (<see cref="Tools"/>), (2–4) the system text, project material and the step's own material
/// (<see cref="LlmPromptParts"/>), (5) the conversation, only ever added to. The cache key
/// (<see cref="CacheKey"/>) is a hash of the project and the agent, so parallel steps of one agent share parts 1 to 3.
/// The adapters place the markers: Anthropic after parts 2, 3 and 4 and on the newest message; OpenAI sends part 2 as the
/// first developer message; OpenAI and xAI send the cache key; the others cache automatically.
/// </summary>
public static class LlmPromptLayout
{
    /// <summary>The prefix of every cache key.</summary>
    public const string CacheKeyPrefix = "tevrin-";

    /// <summary>The tools in a fixed order: by name (ordinal), so the same set is the same bytes on every turn and step.</summary>
    public static IReadOnlyList<LlmToolDefinition> Tools(IEnumerable<LlmToolDefinition> tools)
    {
        ArgumentNullException.ThrowIfNull(tools);
        return [.. tools.OrderBy(t => t.Name, StringComparer.Ordinal)];
    }

    /// <summary>
    /// The prompt-cache key of <paramref name="agent"/> in <paramref name="projectId"/>: <see cref="CacheKeyPrefix"/> and the
    /// first 32 hex digits of SHA-256(<c>{projectId:N}/{agent}</c>). Stable across runs and steps; reveals neither.
    /// </summary>
    public static string CacheKey(Guid projectId, string agent)
    {
        ArgumentException.ThrowIfNullOrEmpty(agent);
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{projectId:N}/{agent}"));
        return CacheKeyPrefix + Convert.ToHexStringLower(hash.AsSpan(0, 16));
    }

    /// <summary>
    /// The request for <paramref name="parts"/>: <see cref="LlmRequest.System"/> is the concatenation of parts 2 to 4 and
    /// <see cref="LlmRequest.SystemParts"/> the non-empty ones; the messages are <see cref="LlmPromptParts.Material"/> (as
    /// the stable first message) followed by <paramref name="conversation"/>.
    /// </summary>
    public static LlmRequest Build(
        LlmPromptParts parts,
        Guid projectId,
        string agent,
        string model,
        IReadOnlyList<LlmMessage>? conversation = null,
        int? maxTokens = null,
        int? contextTokens = null,
        string? apiKey = null)
    {
        ArgumentNullException.ThrowIfNull(parts);
        ArgumentException.ThrowIfNullOrEmpty(agent);
        IReadOnlyList<string> system = [.. new[] { parts.System, parts.Project, parts.Stage }.Where(p => !string.IsNullOrEmpty(p)).Select(p => p!)];
        IReadOnlyList<LlmMessage> messages = parts.Material is null
            ? [.. conversation ?? []]
            : [new LlmMessage(LlmRole.User, parts.Material), .. conversation ?? []];
        return new LlmRequest
        {
            Model = model,
            System = string.Concat(system),
            SystemParts = system.Count == 0 ? null : system,
            Messages = messages,
            FirstMessageStable = parts.Material is not null,
            CacheKey = CacheKey(projectId, agent),
            Agent = agent,
            MaxTokens = maxTokens,
            ContextTokens = contextTokens,
            ApiKey = apiKey,
        };
    }
}
