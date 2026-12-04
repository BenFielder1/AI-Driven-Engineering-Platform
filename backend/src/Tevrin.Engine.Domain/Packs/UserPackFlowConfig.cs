using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>FR-458 (1.0.0): a communication flow's settings, read from its <c>config</c> JSON by
/// <see cref="UserPackFlows.Parse"/>. <see cref="AgentKeys"/> are the pack agents it arranges, in config order.</summary>
public abstract record FlowConfig
{
    public abstract IReadOnlyList<string> AgentKeys { get; }
}

/// <summary>FR-458 <c>conversation</c>: <c>{ participants: [{ agent, role }], opener: &lt;role&gt;, max_turns, stop: { phrase } }</c>.
/// <see cref="StopPhrase"/> is optional (the conversation then stops at <see cref="MaxTurns"/>).</summary>
public sealed record ConversationFlowConfig(IReadOnlyList<ConversationParticipant> Participants, string Opener, int MaxTurns, string? StopPhrase) : FlowConfig
{
    public override IReadOnlyList<string> AgentKeys => [.. Participants.Select(p => p.Agent)];
}

/// <summary>FR-458 <c>debate</c>: one side of the debate, its agents run in order.</summary>
public sealed record DebateBranch(string Name, IReadOnlyList<string> Agents);

/// <summary>FR-458 <c>debate</c>: <c>{ branches: [{ name, agents: [...] }] }</c>, run in parallel and joined.</summary>
public sealed record DebateFlowConfig(IReadOnlyList<DebateBranch> Branches) : FlowConfig
{
    public override IReadOnlyList<string> AgentKeys => [.. Branches.SelectMany(b => b.Agents)];
}

/// <summary>FR-458 <c>ensemble</c>: <c>{ agents: [...], aggregator }</c>: the agents answer in isolation, then the aggregator
/// combines them.</summary>
public sealed record EnsembleFlowConfig(IReadOnlyList<string> Agents, string Aggregator) : FlowConfig
{
    public override IReadOnlyList<string> AgentKeys => [.. Agents, Aggregator];
}

/// <summary>FR-458 <c>map</c>: <c>{ agent, over: &lt;array path&gt;, reducer?, max_items, max_parallel }</c>. <see cref="Over"/>
/// is the array path inside the stage's first input (empty: the input itself is the array).</summary>
public sealed record MapFlowConfig(string Agent, string Over, string? Reducer, int MaxItems, int MaxParallel) : FlowConfig
{
    public override IReadOnlyList<string> AgentKeys => Reducer is null ? [Agent] : [Agent, Reducer];
}

/// <summary>FR-458 <c>variants</c>: <c>{ agent, count, select: gate | { agent } }</c>; <see cref="SelectAgent"/> <c>null</c>
/// means a person picks at a gate.</summary>
public sealed record VariantsFlowConfig(string Agent, int Count, string? SelectAgent) : FlowConfig
{
    public override IReadOnlyList<string> AgentKeys => SelectAgent is null ? [Agent] : [Agent, SelectAgent];
}

/// <summary>The outcome of reading a flow's settings: the config when there are no errors.</summary>
public sealed record FlowConfigResult(FlowConfig? Config, IReadOnlyList<DomainError> Errors)
{
    public bool IsValid => Config is not null && Errors.Count == 0;
}

/// <summary>
/// FR-458, §4.105 (1.0.0): the rules of a flow's settings, per kind. Pure. Every problem is a <c>VALIDATION</c> error naming
/// its field under <c>config</c> (e.g. <c>config.participants[1].role</c>). Agents must be the pack's own and appear once
/// in a flow (an engine pipeline binds each agent key once). Limits follow the user-pack rules (§4.105): a conversation
/// runs at most 40 turns; a map at most 200 items and 8 at a time.
/// </summary>
public static partial class UserPackFlows
{
    public const int MinParticipants = ConversationDefinition.MinParticipants;
    public const int MaxParticipants = ConversationDefinition.MaxParticipants;
    public const int DefaultMaxTurns = ConversationDefinition.DefaultMaxTurns;
    public const int MaxTurns = UserPackDefinitionRules.MaxConversationTurns;
    public const int MaxStopPhraseLength = 200;
    public const int MinDebateBranches = ParallelDefinition.MinBranches;
    public const int MaxDebateBranches = 5;
    public const int MaxAgentsPerBranch = 5;
    public const int MinEnsembleAgents = FanOutDefinition.MinBranches;
    public const int MaxEnsembleAgents = FanOutDefinition.MaxBranches;
    public const int MaxMapItems = UserPackDefinitionRules.MaxMapItems;
    public const int MaxMapParallel = UserPackDefinitionRules.MaxMapParallel;
    public const int MinVariants = VariantsDefinition.MinCount;
    public const int MaxVariants = VariantsDefinition.MaxCount;

    /// <summary>The value of <c>select</c> that raises a gate.</summary>
    public const string SelectGate = "gate";

    /// <summary>
    /// Reads <paramref name="configJson"/> (a JSON object; <c>null</c> reads as <c>{}</c>) as a <paramref name="kind"/> flow.
    /// With <paramref name="packAgents"/>, every agent must be one of them; <c>null</c> skips that check.
    /// </summary>
    public static FlowConfigResult Parse(UserPackFlowKind kind, string? configJson, IReadOnlyCollection<string>? packAgents)
    {
        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(configJson ?? "{}");
            root = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return new FlowConfigResult(null, [Invalid("config", "A flow's settings are a JSON object.")]);
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            return new FlowConfigResult(null, [Invalid("config", "A flow's settings are a JSON object.")]);
        }

        var reader = new Reader(packAgents);
        FlowConfig? config = kind switch
        {
            UserPackFlowKind.Conversation => reader.Conversation(root),
            UserPackFlowKind.Debate => reader.Debate(root),
            UserPackFlowKind.Ensemble => reader.Ensemble(root),
            UserPackFlowKind.Map => reader.Map(root),
            UserPackFlowKind.Variants => reader.Variants(root),
            _ => null,
        };
        if (config is not null)
        {
            reader.Distinct(config.AgentKeys);
        }

        return new FlowConfigResult(reader.Errors.Count == 0 ? config : null, reader.Errors);
    }

    /// <summary>The pack agents <paramref name="flow"/> uses (none when its settings don't read).</summary>
    public static IReadOnlyList<string> AgentsOf(UserPackFlow flow)
    {
        ArgumentNullException.ThrowIfNull(flow);
        return Parse(flow.Kind, flow.Config, null).Config?.AgentKeys.Distinct(StringComparer.Ordinal).ToList() ?? [];
    }

    /// <summary>§4.103: the keys of the flows of <paramref name="content"/> that use agent <paramref name="agentKey"/>, in key
    /// order (a used agent can't be deleted).</summary>
    public static IReadOnlyList<string> FlowsUsing(UserPackContent content, string agentKey)
    {
        ArgumentNullException.ThrowIfNull(content);
        return [.. content.Flows
            .Where(f => AgentsOf(f).Contains(agentKey, StringComparer.Ordinal))
            .Select(f => f.Key)
            .Order(StringComparer.Ordinal)];
    }

    private static DomainError Invalid(string field, string message) =>
        new(EngineErrorCodes.Validation, message) { Field = field };

    [GeneratedRegex(@"^[a-z][a-z0-9_-]{0,39}\z", RegexOptions.CultureInvariant)]
    private static partial Regex RolePattern();

    [GeneratedRegex(@"^[a-z][a-z0-9_]{0,19}\z", RegexOptions.CultureInvariant)]
    private static partial Regex BranchNamePattern();

    // The engine's map item path (§4.68).
    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*(\.[A-Za-z_][A-Za-z0-9_]*)*\z", RegexOptions.CultureInvariant)]
    private static partial Regex ItemPathPattern();

    private sealed class Reader(IReadOnlyCollection<string>? packAgents)
    {
        public List<DomainError> Errors { get; } = [];

        public ConversationFlowConfig? Conversation(JsonElement root)
        {
            Known(root, "config", "participants", "opener", "max_turns", "stop");
            var participants = new List<ConversationParticipant>();
            var roles = new HashSet<string>(StringComparer.Ordinal);
            var items = Array(root, "participants", "config.participants") ?? [];
            if (root.TryGetProperty("participants", out var list) && list.ValueKind == JsonValueKind.Array
                && items.Count is < MinParticipants or > MaxParticipants)
            {
                Error("config.participants", $"A conversation has {MinParticipants}–{MaxParticipants} participants.");
            }

            for (var i = 0; i < items.Count; i++)
            {
                var at = $"config.participants[{i}]";
                if (items[i].ValueKind != JsonValueKind.Object)
                {
                    Error(at, "A participant is { agent, role }.");
                    continue;
                }

                Known(items[i], at, "agent", "role");
                var agent = Agent(items[i], "agent", $"{at}.agent");
                var role = Text(items[i], "role", $"{at}.role", required: true);
                if (role is not null && !RolePattern().IsMatch(role))
                {
                    Error($"{at}.role", "A role is 1–40 lower-case letters, digits, '_' or '-', starting with a letter.");
                    role = null;
                }
                else if (role is not null && !roles.Add(role))
                {
                    Error($"{at}.role", $"Role '{role}' is used by two participants.");
                }

                if (agent is not null && role is not null)
                {
                    participants.Add(new ConversationParticipant(agent, role));
                }
            }

            var opener = Text(root, "opener", "config.opener", required: true);
            if (opener is not null && items.Count > 0 && !roles.Contains(opener))
            {
                Error("config.opener", $"'{opener}' isn't one of the participants' roles.");
            }

            var turns = Int(root, "max_turns", "config.max_turns", 1, MaxTurns) ?? DefaultMaxTurns;
            var phrase = StopPhrase(root);
            return opener is null ? null : new ConversationFlowConfig(participants, opener, turns, phrase);
        }

        public DebateFlowConfig? Debate(JsonElement root)
        {
            Known(root, "config", "branches");
            if (Array(root, "branches", "config.branches") is not { } items)
            {
                return null;
            }

            if (items.Count is < MinDebateBranches or > MaxDebateBranches)
            {
                Error("config.branches", $"A debate has {MinDebateBranches}–{MaxDebateBranches} branches.");
            }

            var branches = new List<DebateBranch>();
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (var i = 0; i < items.Count; i++)
            {
                var at = $"config.branches[{i}]";
                if (items[i].ValueKind != JsonValueKind.Object)
                {
                    Error(at, "A branch is { name, agents: [...] }.");
                    continue;
                }

                Known(items[i], at, "name", "agents");
                var name = Text(items[i], "name", $"{at}.name", required: true);
                if (name is not null && !BranchNamePattern().IsMatch(name))
                {
                    Error($"{at}.name", "A branch name is 1–20 lower-case letters, digits or '_', starting with a letter.");
                }
                else if (name is not null && !names.Add(name))
                {
                    Error($"{at}.name", $"Branch '{name}' is named twice.");
                }

                var agents = AgentList(items[i], "agents", $"{at}.agents", 1, MaxAgentsPerBranch);
                if (name is not null && agents is not null)
                {
                    branches.Add(new DebateBranch(name, agents));
                }
            }

            return new DebateFlowConfig(branches);
        }

        public EnsembleFlowConfig? Ensemble(JsonElement root)
        {
            Known(root, "config", "agents", "aggregator");
            var agents = AgentList(root, "agents", "config.agents", MinEnsembleAgents, MaxEnsembleAgents);
            var aggregator = Agent(root, "aggregator", "config.aggregator");
            return agents is null || aggregator is null ? null : new EnsembleFlowConfig(agents, aggregator);
        }

        public MapFlowConfig? Map(JsonElement root)
        {
            Known(root, "config", "agent", "over", "reducer", "max_items", "max_parallel");
            var agent = Agent(root, "agent", "config.agent");
            var over = Text(root, "over", "config.over", required: false) ?? string.Empty;
            if (over.Length > 0 && !ItemPathPattern().IsMatch(over))
            {
                Error("config.over", "'over' is an array path such as 'items' or 'data.rows' (empty: the input itself).");
            }

            var reducer = root.TryGetProperty("reducer", out var r) && r.ValueKind != JsonValueKind.Null ? Agent(root, "reducer", "config.reducer") : null;
            var maxItems = Int(root, "max_items", "config.max_items", 1, MaxMapItems) ?? MaxMapItems;
            var maxParallel = Int(root, "max_parallel", "config.max_parallel", 1, MaxMapParallel) ?? MaxMapParallel;
            return agent is null ? null : new MapFlowConfig(agent, over, reducer, maxItems, maxParallel);
        }

        public VariantsFlowConfig? Variants(JsonElement root)
        {
            Known(root, "config", "agent", "count", "select");
            var agent = Agent(root, "agent", "config.agent");
            var count = Int(root, "count", "config.count", MinVariants, MaxVariants);
            if (count is null && !root.TryGetProperty("count", out _))
            {
                Error("config.count", $"'count' is required: {MinVariants}–{MaxVariants} drafts.");
            }

            string? selectAgent = null;
            var selectValid = true;
            if (!root.TryGetProperty("select", out var select) || select.ValueKind == JsonValueKind.Null)
            {
                Error("config.select", "'select' is required: 'gate', or { agent } for an agent that picks.");
                selectValid = false;
            }
            else if (select.ValueKind == JsonValueKind.String)
            {
                if (select.GetString() != SelectGate)
                {
                    Error("config.select", "'select' is 'gate', or { agent } for an agent that picks.");
                    selectValid = false;
                }
            }
            else if (select.ValueKind == JsonValueKind.Object)
            {
                Known(select, "config.select", "agent");
                selectAgent = Agent(select, "agent", "config.select.agent");
                selectValid = selectAgent is not null;
            }
            else
            {
                Error("config.select", "'select' is 'gate', or { agent } for an agent that picks.");
                selectValid = false;
            }

            return agent is null || count is null || !selectValid ? null : new VariantsFlowConfig(agent, count.Value, selectAgent);
        }

        public void Distinct(IReadOnlyList<string> keys)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var key in keys.Where(k => !seen.Add(k)).Distinct(StringComparer.Ordinal))
            {
                Error("config", $"Agent '{key}' appears twice in this flow; a flow uses each agent once.");
            }
        }

        private string? StopPhrase(JsonElement root)
        {
            if (!root.TryGetProperty("stop", out var stop) || stop.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (stop.ValueKind != JsonValueKind.Object)
            {
                Error("config.stop", "'stop' is { phrase }.");
                return null;
            }

            Known(stop, "config.stop", "phrase");
            var phrase = Text(stop, "phrase", "config.stop.phrase", required: true);
            if (phrase is not null && phrase.Length > MaxStopPhraseLength)
            {
                Error("config.stop.phrase", $"Use at most {MaxStopPhraseLength} characters.");
                return null;
            }

            return phrase;
        }

        private void Known(JsonElement obj, string at, params string[] names)
        {
            foreach (var property in obj.EnumerateObject().Where(p => !names.Contains(p.Name, StringComparer.Ordinal)))
            {
                Error($"{at}.{property.Name}", $"'{property.Name}' isn't a setting here.");
            }
        }

        private List<JsonElement>? Array(JsonElement obj, string name, string field)
        {
            if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                Error(field, $"'{name}' is required.");
                return null;
            }

            if (value.ValueKind != JsonValueKind.Array)
            {
                Error(field, $"'{name}' is a list.");
                return null;
            }

            return [.. value.EnumerateArray()];
        }

        private List<string>? AgentList(JsonElement obj, string name, string field, int min, int max)
        {
            if (Array(obj, name, field) is not { } items)
            {
                return null;
            }

            if (items.Count < min || items.Count > max)
            {
                Error(field, min == max ? $"List {min} agents." : $"List {min}–{max} agents.");
            }

            var agents = new List<string>();
            for (var i = 0; i < items.Count; i++)
            {
                if (AgentValue(items[i], $"{field}[{i}]") is { } key)
                {
                    agents.Add(key);
                }
            }

            return agents.Count == items.Count ? agents : null;
        }

        private string? Agent(JsonElement obj, string name, string field)
        {
            if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                Error(field, $"'{name}' is required: one of the pack's agents.");
                return null;
            }

            return AgentValue(value, field);
        }

        private string? AgentValue(JsonElement value, string field)
        {
            if (value.ValueKind != JsonValueKind.String || string.IsNullOrEmpty(value.GetString()))
            {
                Error(field, "Name one of the pack's agents by its key.");
                return null;
            }

            var key = value.GetString()!;
            if (packAgents is not null && !packAgents.Contains(key, StringComparer.Ordinal))
            {
                Error(field, $"'{key}' isn't one of this pack's agents.");
                return null;
            }

            return key;
        }

        private string? Text(JsonElement obj, string name, string field, bool required)
        {
            if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                if (required)
                {
                    Error(field, $"'{name}' is required.");
                }

                return null;
            }

            if (value.ValueKind != JsonValueKind.String || (required && string.IsNullOrWhiteSpace(value.GetString())))
            {
                Error(field, $"'{name}' is text.");
                return null;
            }

            return value.GetString();
        }

        private int? Int(JsonElement obj, string name, string field, int min, int max)
        {
            if (!obj.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (value.ValueKind != JsonValueKind.Number
                || !int.TryParse(value.GetRawText(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
                || number < min || number > max)
            {
                Error(field, $"'{name}' is a whole number from {min} to {max}.");
                return null;
            }

            return number;
        }

        private void Error(string field, string message) => Errors.Add(Invalid(field, message));
    }
}
