using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Tevrin.Domain.RepoTools;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.IntegrationTests.Support;

/// <summary>
/// One conversation of <see cref="ScriptedConversation"/>: its tool turns, then <see cref="Final"/>. <see cref="AtLimit"/> is
/// the answer when a limit ends it first. With <see cref="Crash"/> the provider fails after the turns, instead of an answer.
/// </summary>
public sealed record StepScript(IReadOnlyList<IReadOnlyList<FakeToolCall>> Turns, string Final = "Done as asked.")
{
    public string? AtLimit { get; init; }

    public bool Crash { get; init; }

    /// <summary>Runs before the turn with this number (0: the first), e.g. someone else changing the step meanwhile.</summary>
    public (int Turn, Action Do)? Before { get; init; }

    /// <summary>The text of the last tool turn (long text uses up a token budget).</summary>
    public string LastTurnText { get; init; } = string.Empty;
}

/// <summary>
/// A Fake agent that works through its tools as scripted, one <see cref="StepScript"/> per conversation in the order they
/// start (the last one repeats), and records what it was sent. Register it with <see cref="StepConversations.WithConversation"/>.
/// </summary>
public sealed class ScriptedConversation(string agent, params StepScript[] scripts) : IFakeToolConversation
{
    private readonly ConcurrentQueue<LlmRequest> _requests = new();
    private readonly ConcurrentQueue<LlmToolRequest> _turns = new();

    public string Agent => agent;

    /// <summary>One request per conversation: the shared part of the prompt is in its system text, the step's own in its message.</summary>
    public IReadOnlyList<LlmRequest> Requests => [.. _requests];

    /// <summary>Every turn of every conversation, in order.</summary>
    public IReadOnlyList<LlmToolRequest> Turns => [.. _turns];

    /// <summary>The step's own part of the prompt of each conversation.</summary>
    public IReadOnlyList<string> Prompts => [.. _requests.Select(r => r.Messages[0].Content)];

    /// <summary>Every tool result the conversations got, in order.</summary>
    public IReadOnlyList<LlmToolResult> Results =>
        [.. _turns.GroupBy(t => t.Request).SelectMany(g => g.Last().Exchanges).SelectMany(e => e.Results)];

    public FakeToolTurn NextTurn(LlmToolRequest toolRequest, string reply)
    {
        ArgumentNullException.ThrowIfNull(toolRequest);
        _turns.Enqueue(toolRequest);
        if (_requests.LastOrDefault() is not { } last || !ReferenceEquals(last, toolRequest.Request))
        {
            _requests.Enqueue(toolRequest.Request);
        }

        var script = scripts[Math.Min(_requests.Count, scripts.Length) - 1];
        var made = toolRequest.Exchanges.Count;
        if (script.Before is { } before && before.Turn == made)
        {
            before.Do();
        }

        if (toolRequest.ForceFinalAnswer)
        {
            return FakeToolTurn.Answer(script.AtLimit ?? script.Final);
        }

        if (made < script.Turns.Count)
        {
            return new FakeToolTurn(made == script.Turns.Count - 1 ? script.LastTurnText : string.Empty, script.Turns[made]);
        }

        return script.Crash
            ? throw new LlmProviderException("The provider is gone.", transient: true, statusCode: 529)
            : FakeToolTurn.Answer(script.Final);
    }
}

/// <summary>Hosts and tool calls for tests of an execution step's conversations (FR-628–FR-634).</summary>
public static class StepConversations
{
    /// <summary>The factory whose <see cref="ScriptedConversation.Agent"/> does exactly what <paramref name="conversation"/> says.</summary>
    public static WebApplicationFactory<Program> WithConversation(WebApplicationFactory<Program> factory, IFakeToolConversation conversation) =>
        factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.AddSingleton<IFakeToolScript>(new FakeToolScript(conversation.Agent, []));
            services.AddSingleton(conversation);
        }));

    /// <summary>The factory with a Fake model that takes no tools (as an Ollama model without them) and <paramref name="responders"/>.</summary>
    public static WebApplicationFactory<Program> WithoutTools(WebApplicationFactory<Program> factory, params IFakeAgentResponder[] responders) =>
        factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            foreach (var responder in responders)
            {
                services.AddSingleton(responder);
            }

            services.RemoveAll<ILlmProvider>();
            services.AddTransient<ILlmProvider, ToollessFakeProvider>();
        }));

    public static FakeToolCall Write(string path, string content) =>
        new(RepoToolNames.WriteFile, JsonSerializer.Serialize(new { path, content }));

    public static FakeToolCall Edit(string path, string oldText, string newText) =>
        new(RepoToolNames.EditFile, JsonSerializer.Serialize(new { path, oldText, newText }));

    public static FakeToolCall Delete(string path) => new(RepoToolNames.DeleteFile, JsonSerializer.Serialize(new { path }));

    public static FakeToolCall List() => new(RepoToolNames.ListFiles, """{"path":"."}""");

    private sealed class ToollessFakeProvider(FakeLlmProvider inner) : ILlmProvider
    {
        public LlmProvider Kind => inner.Kind;

        public Task<LlmCompletion> CompleteAsync(LlmRequest request, CancellationToken cancellationToken) => inner.CompleteAsync(request, cancellationToken);
    }
}
