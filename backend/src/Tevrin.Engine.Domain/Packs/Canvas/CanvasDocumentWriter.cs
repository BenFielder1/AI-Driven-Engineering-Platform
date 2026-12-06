using System.Text;
using System.Text.Json;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Engine.Domain.Packs.Canvas;

/// <summary>
/// FR-459: writes a canvas document as the JSON <see cref="CanvasDocumentReader"/> reads (used when an imported YAML
/// pipeline opens in <c>canvas</c> mode). Empty lists and unset values are left out; numbers are plain decimals, so the
/// text is storable as <c>jsonb</c> (<see cref="StoredJson"/>).
/// </summary>
public static class CanvasDocumentWriter
{
    public static string Write(CanvasDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        using var buffer = new MemoryStream();
        using (var json = new Utf8JsonWriter(buffer))
        {
            json.WriteStartObject();
            json.WriteStartArray("nodes");
            foreach (var node in document.Nodes)
            {
                json.WriteStartObject();
                json.WriteString("id", node.Id);
                json.WriteString("type", node.Type.ToWire());
                json.WriteStartObject("position");
                json.WriteNumber("x", Math.Round(node.Position.X));
                json.WriteNumber("y", Math.Round(node.Position.Y));
                json.WriteEndObject();
                json.WritePropertyName("data");
                Data(json, node.Data);
                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteStartArray("edges");
            foreach (var edge in document.Edges)
            {
                json.WriteStartObject();
                json.WriteString("id", edge.Id);
                json.WriteString("source", edge.Source);
                json.WriteString("target", edge.Target);
                json.WriteString("kind", edge.Kind.ToWire());
                if (edge.MaxIterations is { } cap)
                {
                    json.WriteNumber("maxIterations", cap);
                }

                json.WriteEndObject();
            }

            json.WriteEndArray();
            json.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static void Data(Utf8JsonWriter json, CanvasNodeData data)
    {
        json.WriteStartObject();
        Text(json, "title", data.Title);
        Text(json, "agent", data.Agent);
        List(json, "inputs", data.Inputs);
        Text(json, "output", data.Output);
        Checks(json, "validators", data.Validators);
        if (data.OnInvalid is { } invalid)
        {
            json.WriteStartObject("onInvalid");
            json.WriteNumber("retry", invalid.Retry);
            json.WriteString("then", invalid.Then.ToWire());
            json.WriteEndObject();
        }

        Checks(json, "veto", data.Veto);
        Checks(json, "requires", data.Requires);
        Text(json, "rule", data.Rule);
        Text(json, "toolPolicy", data.ToolPolicy?.ToWire());
        Text(json, "gateType", data.GateType);
        Text(json, "approves", data.Approves);
        List(json, "modes", [.. data.Modes.Select(m => m.ToWire())]);
        Text(json, "description", data.Description);
        Text(json, "flow", data.Flow);
        Text(json, "branchOutput", data.BranchOutput);
        if (data.BranchOutputs.Count > 0)
        {
            json.WriteStartObject("branchOutputs");
            foreach (var (branch, key) in data.BranchOutputs.OrderBy(b => b.Key, StringComparer.Ordinal))
            {
                json.WriteString(branch, key);
            }

            json.WriteEndObject();
        }

        Text(json, "status", data.Status?.ToWire());
        json.WriteEndObject();
    }

    private static void Text(Utf8JsonWriter json, string name, string? value)
    {
        if (value is not null)
        {
            json.WriteString(name, value);
        }
    }

    /// <summary>FR-513: an agent entry as its key, a rule entry as <c>{ "rule": "&lt;key&gt;" }</c>.</summary>
    private static void Checks(Utf8JsonWriter json, string name, IReadOnlyList<CanvasCheck> checks)
    {
        if (checks.Count == 0)
        {
            return;
        }

        json.WriteStartArray(name);
        foreach (var check in checks)
        {
            if (check.Rule is { } rule)
            {
                json.WriteStartObject();
                json.WriteString("rule", rule);
                json.WriteEndObject();
            }
            else
            {
                json.WriteStringValue(check.Agent);
            }
        }

        json.WriteEndArray();
    }

    private static void List(Utf8JsonWriter json, string name, IReadOnlyList<string> values)
    {
        if (values.Count == 0)
        {
            return;
        }

        json.WriteStartArray(name);
        foreach (var value in values)
        {
            json.WriteStringValue(value);
        }

        json.WriteEndArray();
    }
}
