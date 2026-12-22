using Microsoft.Extensions.Options;
using Tevrin.Domain.Agents;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.Api.Agents;

/// <summary>
/// FR-631, §4.136: the limits of the SDLC agents' conversations (section <c>AgentLimits</c>). The defaults are
/// <see cref="AgentLimits.Execution"/> and <see cref="AgentLimits.Other"/>. An execution step's number of tool calls is the
/// project's own setting (<c>projects.max_step_tool_calls</c>, 80 by default), so it isn't an option here. Other pipelines' agents keep the loop's defaults.
/// </summary>
public sealed class AgentLimitsOptions
{
    public const string Section = "AgentLimits";

    /// <summary>An execution step's conversation.</summary>
    public ExecutionLimits Execution { get; set; } = new();

    /// <summary>Every other SDLC agent's conversation; it can't be continued, so its continuations stay 0.</summary>
    public ConversationLimits Other { get; set; } = new();
}

/// <summary>An execution conversation's limits, as configured.</summary>
public sealed class ExecutionLimits
{
    public int MaxTurns { get; set; } = AgentLimits.Execution.MaxTurns;

    public int MaxToolOutputKilobytes { get; set; } = AgentLimits.Execution.MaxToolOutputBytes / 1024;

    public int MaxContinuations { get; set; } = AgentLimits.Execution.MaxContinuations;

    /// <summary>These limits with the project's number of tool calls.</summary>
    public AgentLimits ToLimits(int maxToolCalls) =>
        new AgentLimits(maxToolCalls, MaxTurns, MaxToolOutputKilobytes * 1024, MaxContinuations).WithOwnerToolCalls(maxToolCalls);
}

/// <summary>Another agent's limits, as configured.</summary>
public sealed class ConversationLimits
{
    public int MaxToolCalls { get; set; } = AgentLimits.Other.MaxToolCalls;

    public int MaxTurns { get; set; } = AgentLimits.Other.MaxTurns;

    public int MaxToolOutputKilobytes { get; set; } = AgentLimits.Other.MaxToolOutputBytes / 1024;

    public int MaxContinuations { get; set; } = AgentLimits.Other.MaxContinuations;

    public AgentLimits ToLimits() => new(MaxToolCalls, MaxTurns, MaxToolOutputKilobytes * 1024, MaxContinuations);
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
        var (execution, other) = (options.Execution, options.Other);
        List<string> failures =
        [
            .. Failures(nameof(options.Execution), null, execution.MaxTurns, execution.MaxToolOutputKilobytes, execution.MaxContinuations),
            .. Failures(nameof(options.Other), other.MaxToolCalls, other.MaxTurns, other.MaxToolOutputKilobytes, other.MaxContinuations),
        ];
        if (options.Other.MaxContinuations != 0)
        {
            failures.Add($"{AgentLimitsOptions.Section}:Other:MaxContinuations must be 0: only an execution step can be continued.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    private static IEnumerable<string> Failures(string kind, int? toolCalls, int turns, int kilobytes, int continuations)
    {
        foreach (var (field, value, min, max) in new[]
        {
            (nameof(ConversationLimits.MaxToolCalls), toolCalls ?? 1, 1, AgentLimits.MaxOwnerToolCalls),
            (nameof(ConversationLimits.MaxTurns), turns, 2, MaxTurnsAllowed),
            (nameof(ConversationLimits.MaxToolOutputKilobytes), kilobytes, 1, MaxKilobytesAllowed),
            (nameof(ConversationLimits.MaxContinuations), continuations, 0, MaxContinuationsAllowed),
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
