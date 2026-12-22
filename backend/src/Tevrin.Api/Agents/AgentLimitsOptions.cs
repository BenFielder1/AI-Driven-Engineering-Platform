using Microsoft.Extensions.Options;
using Tevrin.Domain.Agents;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.Api.Agents;

/// <summary>
/// FR-631, §4.136: the limits of the SDLC agents' conversations (section <c>AgentLimits</c>). The defaults are
/// <see cref="AgentLimits.Execution"/> and <see cref="AgentLimits.Other"/>. A project's own number of tool calls
/// (<c>projects.max_step_tool_calls</c>) replaces the execution one. Other pipelines' agents keep the loop's defaults.
/// </summary>
public sealed class AgentLimitsOptions
{
    public const string Section = "AgentLimits";

    /// <summary>An execution step's conversation.</summary>
    public ConversationLimits Execution { get; set; } = ConversationLimits.Of(AgentLimits.Execution);

    /// <summary>Every other SDLC agent's conversation; it can't be continued, so its continuations stay 0.</summary>
    public ConversationLimits Other { get; set; } = ConversationLimits.Of(AgentLimits.Other);
}

/// <summary>One kind of conversation's limits, as configured.</summary>
public sealed class ConversationLimits
{
    public int MaxToolCalls { get; set; }

    public int MaxTurns { get; set; }

    public int MaxToolOutputKilobytes { get; set; }

    public int MaxContinuations { get; set; }

    public AgentLimits ToLimits() => new(MaxToolCalls, MaxTurns, MaxToolOutputKilobytes * 1024, MaxContinuations);

    internal static ConversationLimits Of(AgentLimits limits) => new()
    {
        MaxToolCalls = limits.MaxToolCalls,
        MaxTurns = limits.MaxTurns,
        MaxToolOutputKilobytes = limits.MaxToolOutputBytes / 1024,
        MaxContinuations = limits.MaxContinuations,
    };
}

/// <summary>FR-631: refuses to start the host with limits an agent couldn't work with.</summary>
public sealed class AgentLimitsOptionsValidator : IValidateOptions<AgentLimitsOptions>
{
    private const int MaxTurnsAllowed = 500;
    private const int MaxKilobytesAllowed = 10_000;
    private const int MaxContinuationsAllowed = 10;

    public ValidateOptionsResult Validate(string? name, AgentLimitsOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        List<string> failures = [.. Failures(nameof(options.Execution), options.Execution), .. Failures(nameof(options.Other), options.Other)];
        if (!AgentLimits.IsOwnerToolCalls(options.Execution.MaxToolCalls))
        {
            failures.Add($"{AgentLimitsOptions.Section}:Execution:MaxToolCalls must be {AgentLimits.MinOwnerToolCalls} to {AgentLimits.MaxOwnerToolCalls}.");
        }

        if (options.Other.MaxContinuations != 0)
        {
            failures.Add($"{AgentLimitsOptions.Section}:Other:MaxContinuations must be 0: only an execution step can be continued.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static IEnumerable<string> Failures(string kind, ConversationLimits limits)
    {
        foreach (var (field, value, min, max) in new[]
        {
            (nameof(limits.MaxToolCalls), limits.MaxToolCalls, 1, AgentLimits.MaxOwnerToolCalls),
            (nameof(limits.MaxTurns), limits.MaxTurns, 2, MaxTurnsAllowed),
            (nameof(limits.MaxToolOutputKilobytes), limits.MaxToolOutputKilobytes, 1, MaxKilobytesAllowed),
            (nameof(limits.MaxContinuations), limits.MaxContinuations, 0, MaxContinuationsAllowed),
        })
        {
            if (value < min || value > max)
            {
                yield return $"{AgentLimitsOptions.Section}:{kind}:{field} must be {min} to {max}.";
            }
        }
    }
}

/// <summary>
/// FR-630–FR-632: a conversation the caller sets up itself (an execution step's): the tools it works with, over a directory
/// the caller owns, how its loop runs, and the run it carries on from.
/// </summary>
public sealed record AgentConversation(Infrastructure.RepoTools.RepoToolSession Tools, LlmToolLoopOptions Loop)
{
    /// <summary>FR-632: the run whose work this one continues (<c>agent_runs.continuation_of</c>).</summary>
    public Guid? ContinuationOf { get; init; }
}
