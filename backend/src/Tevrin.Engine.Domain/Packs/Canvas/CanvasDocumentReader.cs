using System.Text.Json;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Gates;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Packs.Canvas;

/// <summary>The outcome of reading a canvas document: the nodes and edges that read, and a <c>DEF_PARSE</c> diagnostic for
/// each value of the wrong shape (that node or edge is left out).</summary>
public sealed record CanvasReadResult(CanvasDocument? Document, IReadOnlyList<CanvasDiagnostic> Diagnostics);

/// <summary>
/// FR-459, §4.106 (1.0.0): reads a canvas document's JSON. Pure. Wire names are camelCase keys and snake_case values
/// (<c>type: agent | gate | flow | end | compute | fetch</c>, <c>kind: success | reject | veto</c>, <c>toolPolicy: read | write |
/// destructive</c>, <c>modes: [strict | advisory | autonomous]</c>, <c>onInvalid: { retry, then: escalate | fail }</c>,
/// <c>status: completed | failed</c>). FR-513 (M95): a <c>validators</c> or <c>veto</c> entry is an agent's key or
/// <c>{ "rule": "&lt;key&gt;" }</c>; a <c>requires</c> entry is <c>{ "rule": "&lt;key&gt;" }</c>. Unknown keys are ignored (the editor may keep its own state there). A missing
/// <c>edges</c>, <c>position</c> or <c>data</c> reads as empty; an edge's <c>kind</c> defaults to <c>success</c>.
/// </summary>
public static class CanvasDocumentReader
{
    public static CanvasReadResult Read(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Failed("$", "The pipeline has no canvas document.");
        }

        JsonElement root;
        try
        {
            using var document = JsonDocument.Parse(json);
            root = document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return Failed("$", "The canvas document isn't JSON.");
        }

        if (root.ValueKind != JsonValueKind.Object)
        {
            return Failed("$", "A canvas document is an object with 'nodes' and 'edges'.");
        }

        var diagnostics = new List<CanvasDiagnostic>();
        var nodes = new List<CanvasNode>();
        var edges = new List<CanvasEdge>();
        if (!root.TryGetProperty("nodes", out var nodeArray) || nodeArray.ValueKind != JsonValueKind.Array)
        {
            diagnostics.Add(Parse("nodes", "'nodes' must be an array.", null));
        }
        else
        {
            var i = 0;
            foreach (var element in nodeArray.EnumerateArray())
            {
                var node = ReadNode(element, $"nodes[{i++}]", diagnostics);
                if (node is not null)
                {
                    nodes.Add(node);
                }
            }
        }

        if (root.TryGetProperty("edges", out var edgeArray) && edgeArray.ValueKind != JsonValueKind.Null)
        {
            if (edgeArray.ValueKind != JsonValueKind.Array)
            {
                diagnostics.Add(Parse("edges", "'edges' must be an array.", null));
            }
            else
            {
                var j = 0;
                foreach (var element in edgeArray.EnumerateArray())
                {
                    var edge = ReadEdge(element, $"edges[{j++}]", diagnostics);
                    if (edge is not null)
                    {
                        edges.Add(edge);
                    }
                }
            }
        }

        return new CanvasReadResult(new CanvasDocument(nodes, edges), diagnostics);
    }

    private static CanvasNode? ReadNode(JsonElement element, string path, List<CanvasDiagnostic> diagnostics)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            diagnostics.Add(Parse(path, "A node is an object.", null));
            return null;
        }

        var id = String(element, "id");
        if (string.IsNullOrEmpty(id))
        {
            diagnostics.Add(Parse(path + ".id", "A node needs an 'id'.", null));
            return null;
        }

        var errors = new Errors(diagnostics, id, null);
        var typeText = String(element, "type");
        if (!EnumStrings.TryParse(typeText, out CanvasNodeType type))
        {
            errors.Add(path + ".type", $"A node's type is agent, gate, flow, end, compute or fetch, not '{typeText}'.");
            return null;
        }

        var position = new CanvasPosition(0, 0);
        if (element.TryGetProperty("position", out var p) && p.ValueKind != JsonValueKind.Null)
        {
            if (p.ValueKind == JsonValueKind.Object && Number(p, "x") is { } x && Number(p, "y") is { } y)
            {
                position = new CanvasPosition(x, y);
            }
            else
            {
                errors.Add(path + ".position", "A position is { x, y } with numbers.");
            }
        }

        var data = element.TryGetProperty("data", out var d) && d.ValueKind == JsonValueKind.Object
            ? ReadData(d, path + ".data", errors)
            : new CanvasNodeData();
        return new CanvasNode(id, type, position, data);
    }

    private static CanvasNodeData ReadData(JsonElement data, string path, Errors errors)
    {
        CanvasOnInvalid? onInvalid = null;
        if (data.TryGetProperty("onInvalid", out var invalid) && invalid.ValueKind != JsonValueKind.Null)
        {
            var then = invalid.ValueKind == JsonValueKind.Object ? String(invalid, "then") ?? "escalate" : null;
            if (invalid.ValueKind == JsonValueKind.Object && Int(invalid, "retry") is { } retry && EnumStrings.TryParse(then, out InvalidOutcome outcome))
            {
                onInvalid = new CanvasOnInvalid(retry, outcome);
            }
            else
            {
                errors.Add(path + ".onInvalid", "'onInvalid' is { retry: <attempts>, then: escalate | fail }.");
            }
        }

        return new CanvasNodeData
        {
            Title = Text(data, "title", path, errors),
            Agent = Text(data, "agent", path, errors),
            Inputs = Strings(data, "inputs", path, errors),
            Output = Text(data, "output", path, errors),
            Validators = Checks(data, "validators", path, errors, agents: true),
            OnInvalid = onInvalid,
            Veto = Checks(data, "veto", path, errors, agents: true),
            Requires = Checks(data, "requires", path, errors, agents: false),
            Rule = Text(data, "rule", path, errors),
            ToolPolicy = EnumValue<ToolTier>(data, "toolPolicy", path, errors, "read, write or destructive"),
            GateType = Text(data, "gateType", path, errors),
            Approves = Text(data, "approves", path, errors),
            Modes = [.. Strings(data, "modes", path, errors).Select((m, k) => EnumStrings.TryParse(m, out ApprovalMode mode)
                ? mode
                : errors.Invalid<ApprovalMode>($"{path}.modes[{k}]", $"An approval mode is strict, advisory or autonomous, not '{m}'.")).OfType<ApprovalMode>()],
            Description = Text(data, "description", path, errors),
            Flow = Text(data, "flow", path, errors),
            BranchOutput = Text(data, "branchOutput", path, errors),
            BranchOutputs = Map(data, "branchOutputs", path, errors),
            Status = EnumValue<GenericRunStatus>(data, "status", path, errors, "completed or failed"),
        };
    }

    private static CanvasEdge? ReadEdge(JsonElement element, string path, List<CanvasDiagnostic> diagnostics)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            diagnostics.Add(Parse(path, "An edge is an object.", null));
            return null;
        }

        var id = String(element, "id");
        if (string.IsNullOrEmpty(id))
        {
            diagnostics.Add(Parse(path + ".id", "An edge needs an 'id'.", null));
            return null;
        }

        var errors = new Errors(diagnostics, null, id);
        var source = String(element, "source");
        var target = String(element, "target");
        if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(target))
        {
            errors.Add(path, "An edge needs a 'source' and a 'target'.");
            return null;
        }

        var kindText = String(element, "kind") ?? "success";
        if (!EnumStrings.TryParse(kindText, out CanvasEdgeKind kind))
        {
            errors.Add(path + ".kind", $"An edge's kind is success, reject or veto, not '{kindText}'.");
            return null;
        }

        int? cap = null;
        if (element.TryGetProperty("maxIterations", out var max) && max.ValueKind != JsonValueKind.Null)
        {
            cap = max.ValueKind == JsonValueKind.Number && max.TryGetInt32(out var value) ? value : null;
            if (cap is null)
            {
                errors.Add(path + ".maxIterations", "'maxIterations' is a whole number.");
            }
        }

        return new CanvasEdge(id, source, target, kind) { MaxIterations = cap };
    }

    private static string? String(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static double? Number(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number) ? number : null;

    private static int? Int(JsonElement obj, string name) =>
        obj.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number) ? number : null;

    private static string? Text(JsonElement data, string name, string path, Errors errors)
    {
        if (!data.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            errors.Add($"{path}.{name}", $"'{name}' is text.");
            return null;
        }

        var text = value.GetString()!.Trim();
        return text.Length == 0 ? null : text;
    }

    private static List<string> Strings(JsonElement data, string name, string path, Errors errors)
    {
        if (!data.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (value.ValueKind != JsonValueKind.Array || value.EnumerateArray().Any(e => e.ValueKind != JsonValueKind.String))
        {
            errors.Add($"{path}.{name}", $"'{name}' is a list of text.");
            return [];
        }

        return [.. value.EnumerateArray().Select(e => e.GetString()!.Trim()).Where(s => s.Length > 0)];
    }

    /// <summary>FR-513: a list of agent keys (when <paramref name="agents"/>) and <c>{ "rule": "&lt;key&gt;" }</c> objects
    /// (other keys in the object are ignored). An entry of another shape is <c>DEF_PARSE</c> and left out.</summary>
    private static List<CanvasCheck> Checks(JsonElement data, string name, string path, Errors errors, bool agents)
    {
        if (!data.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        var shape = agents ? "an agent's key or { rule: <key> }" : "{ rule: <key> }";
        if (value.ValueKind != JsonValueKind.Array)
        {
            errors.Add($"{path}.{name}", $"'{name}' is a list; each entry is {shape}.");
            return [];
        }

        var checks = new List<CanvasCheck>();
        var k = 0;
        foreach (var entry in value.EnumerateArray())
        {
            var at = $"{path}.{name}[{k++}]";
            if (agents && entry.ValueKind == JsonValueKind.String)
            {
                if (entry.GetString()!.Trim() is { Length: > 0 } agent)
                {
                    checks.Add(CanvasCheck.OfAgent(agent));
                }
            }
            else if (entry.ValueKind == JsonValueKind.Object && String(entry, "rule")?.Trim() is { Length: > 0 } rule)
            {
                checks.Add(CanvasCheck.OfRule(rule));
            }
            else
            {
                errors.Add(at, $"A '{name}' entry is {shape}.");
            }
        }

        return checks;
    }

    private static Dictionary<string, string> Map(JsonElement data, string name, string path, Errors errors)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!data.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return map;
        }

        if (value.ValueKind != JsonValueKind.Object || value.EnumerateObject().Any(p => p.Value.ValueKind != JsonValueKind.String))
        {
            errors.Add($"{path}.{name}", $"'{name}' maps each branch to an artefact key.");
            return map;
        }

        foreach (var property in value.EnumerateObject())
        {
            map[property.Name] = property.Value.GetString()!.Trim();
        }

        return map;
    }

    private static T? EnumValue<T>(JsonElement data, string name, string path, Errors errors, string allowed)
        where T : struct, System.Enum
    {
        var text = Text(data, name, path, errors);
        if (text is null)
        {
            return null;
        }

        return EnumStrings.TryParse(text, out T value) ? value : errors.Invalid<T>($"{path}.{name}", $"'{name}' is {allowed}, not '{text}'.");
    }

    private static CanvasReadResult Failed(string path, string message) => new(null, [Parse(path, message, null)]);

    private static CanvasDiagnostic Parse(string path, string message, string? nodeId) =>
        new(DefinitionErrorCodes.Parse, path, message) { NodeId = nodeId };

    private sealed class Errors(List<CanvasDiagnostic> into, string? nodeId, string? edgeId)
    {
        public void Add(string path, string message) =>
            into.Add(new CanvasDiagnostic(DefinitionErrorCodes.Parse, path, message) { NodeId = nodeId, EdgeId = edgeId });

        public T? Invalid<T>(string path, string message)
            where T : struct
        {
            Add(path, message);
            return null;
        }
    }
}
