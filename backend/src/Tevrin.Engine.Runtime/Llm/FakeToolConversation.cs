namespace Tevrin.Engine.Runtime.Llm;

/// <summary>What the Fake provider does on one turn: calls tools, or answers when there are none.</summary>
public sealed record FakeToolTurn(string Text, IReadOnlyList<FakeToolCall> Calls)
{
    public static FakeToolTurn Answer(string text) => new(text, []);
}

/// <summary>
/// FR-630, FR-632: how the Fake provider works through one agent's tool loop once its <see cref="IFakeToolScript"/> is done,
/// e.g. writing files before it answers. Without one the agent's reply is the answer. Register implementations in DI
/// (<c>AddSingleton&lt;IFakeToolConversation, …&gt;</c>); the last registered for an agent wins. They must be deterministic
/// and keep no state: the exchanges so far are in the request. An exception thrown here is a provider failure.
/// </summary>
public interface IFakeToolConversation
{
    string Agent { get; }

    /// <summary>
    /// The next turn. <paramref name="reply"/> is the agent's reply (<see cref="IFakeAgentResponder"/>), the same on every
    /// turn. Calls are ignored when <see cref="LlmToolRequest.ForceFinalAnswer"/> is set.
    /// </summary>
    FakeToolTurn NextTurn(LlmToolRequest toolRequest, string reply);
}
