using System.Globalization;
using System.Text.Json;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Engine.Domain.Pipelines;

/// <summary>
/// FR-509: what the runtime read for one declared input, before it is written as JSON
/// (<see cref="DeclaredInputValues.Build"/>). Content is converted by the artifact's format: JSON is parsed (text that
/// doesn't parse stays a string), Markdown stays a string, and content of unknown format is parsed only when it is a JSON
/// object or array.
/// </summary>
public abstract record InputData
{
    private InputData()
    {
    }

    /// <summary>One content (<c>output</c>, a current or pinned artifact version); <see cref="Content"/> <c>null</c> when
    /// there is none.</summary>
    public sealed record Text(string? Content, ArtifactFormat? Format) : InputData;

    /// <summary><c>version: all</c>: every version, oldest first.</summary>
    public sealed record Versions(IReadOnlyList<(int Version, string Content)> Items, ArtifactFormat? Format) : InputData;

    /// <summary>A <c>from_runs</c> or <c>aggregate</c> list.</summary>
    public sealed record Entries(IReadOnlyList<AggregateItem> Items, ArtifactFormat? Format) : InputData;

    /// <summary>The run's current declared scores.</summary>
    public sealed record Scores(IReadOnlyList<CurrentOutcome> List) : InputData;

    /// <summary>The run's id and start.</summary>
    public sealed record RunInfo(Guid Id, DateTimeOffset StartedAt) : InputData;

    /// <summary>The engine's clock.</summary>
    public sealed record Clock(DateTimeOffset Now) : InputData;

    /// <summary>The validator agents' warnings.</summary>
    public sealed record Warnings(IReadOnlyList<ValidatorWarning> List) : InputData;

    /// <summary>FR-619: why an artifact's current version can't be read as a JSON object, or <c>null</c>.</summary>
    public sealed record ParseFailure(string? Message) : InputData;

    /// <summary>FR-620: a data source input, filled in by the computation's stage after the source runs (<c>null</c>
    /// until then).</summary>
    public sealed record Pending : InputData;
}

/// <summary>FR-350: one <c>warning</c> finding a validator agent stored (<c>{ agent, path?, claim?, reason, severity }</c>).</summary>
public sealed record ValidatorWarning(string? Agent, string? Path, string? Claim, string Reason)
{
    /// <summary>
    /// The <c>warning</c> findings of stored validator findings, in the order stored. Anything that isn't a JSON array, and
    /// any item that isn't an object with <c>severity: "warning"</c> and a string <c>reason</c>, gives none.
    /// </summary>
    public static IReadOnlyList<ValidatorWarning> Parse(string? stored)
    {
        if (string.IsNullOrEmpty(stored))
        {
            return [];
        }

        try
        {
            using var document = JsonDocument.Parse(stored);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                return [];
            }

            return [.. document.RootElement.EnumerateArray()
                .Where(f => f.ValueKind == JsonValueKind.Object && Text(f, "severity") == "warning" && Text(f, "reason") is not null)
                .Select(f => new ValidatorWarning(Text(f, "agent"), Text(f, "path"), Text(f, "claim"), Text(f, "reason")!))];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? Text(JsonElement item, string name) =>
        item.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}

/// <summary>
/// FR-509: the one fact a guard, handler or rule with declared inputs receives: a JSON object with one property per
/// declared input, in declared order (<c>null</c> for a missing optional input).
/// </summary>
public sealed record DeclaredInputsFact(JsonElement Values)
{
    /// <summary>Input <paramref name="name"/>'s value; a JSON <c>null</c> (<see cref="JsonValueKind.Null"/>) when it is
    /// missing and optional, <see cref="JsonValueKind.Undefined"/> when it isn't declared.</summary>
    public JsonElement this[string name] => Values.ValueKind == JsonValueKind.Object && Values.TryGetProperty(name, out var value) ? value : default;
}

/// <summary>FR-509, §4.120: builds the declared inputs' JSON from what the runtime read. Pure.</summary>
public static class DeclaredInputValues
{
    /// <summary>The time format of <c>now</c>, <c>run.startedAt</c> and an outcome's <c>observedAt</c>: UTC ISO 8601,
    /// fractional seconds only when present (<c>2030-12-02T06:00:00Z</c>).</summary>
    public const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'";

    /// <summary>
    /// The JSON object of <paramref name="declared"/>'s inputs from <paramref name="data"/> (keyed by input name). A
    /// missing artifact version (<see cref="InputData.Text"/> with no content, or no data) is <c>null</c> when the input is
    /// optional (and an <c>output</c> input is <c>null</c> when the stage produced no text); otherwise the build fails with <c>SOURCE_ARTIFACT_MISSING</c> naming the input and its artifact.
    /// </summary>
    public static Result<JsonElement> Build(DeclaredInputs declared, IReadOnlyDictionary<string, InputData> data)
    {
        ArgumentNullException.ThrowIfNull(declared);
        ArgumentNullException.ThrowIfNull(data);
        var missing = declared.Entries
            .Where(e => !e.Optional && e.Kind != DeclaredInputKind.Output && (!data.TryGetValue(e.Name, out var d) || d is InputData.Text { Content: null }))
            .ToList();
        if (missing.Count > 0)
        {
            var names = missing.Select(m => m.Artifact is { } key ? $"'{m.Name}' ({key})" : $"'{m.Name}'").ToList();
            return Result.Failure<JsonElement>(new DomainError(
                EngineErrorCodes.SourceArtifactMissing,
                $"The run has no version of the required input{(names.Count > 1 ? "s" : string.Empty)} {string.Join(", ", names)}.")
            {
                Details = [.. missing.Select(m => m.Name)],
            });
        }

        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var input in declared.Entries)
            {
                writer.WritePropertyName(input.Name);
                Write(writer, data.TryGetValue(input.Name, out var value) ? value : null);
            }

            writer.WriteEndObject();
        }

        using var document = JsonDocument.Parse(buffer.ToArray());
        return Result.Success(document.RootElement.Clone());
    }

    /// <summary>
    /// FR-619 (1.1.0, §4.130): why <paramref name="content"/> (artifact <paramref name="artifact"/>'s current version) can't
    /// be read as a JSON object, as the packs' readers say it: <c>"&lt;artifact&gt; is empty."</c>, <c>"&lt;artifact&gt; is not
    /// valid JSON: …"</c> or <c>"&lt;artifact&gt; is not a JSON object."</c>; <c>null</c> when it can be, or there's no version.
    /// </summary>
    public static string? ParseProblem(string artifact, string? content)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        if (content is null)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(content))
        {
            return $"{artifact} is empty.";
        }

        try
        {
            using var document = JsonDocument.Parse(content);
            return document.RootElement.ValueKind == JsonValueKind.Object ? null : $"{artifact} is not a JSON object.";
        }
        catch (JsonException e)
        {
            return $"{artifact} is not valid JSON: {e.Message}";
        }
    }

    /// <summary>A UTC ISO time (<see cref="TimeFormat"/>).</summary>
    public static string Time(DateTimeOffset at) => at.UtcDateTime.ToString(TimeFormat, CultureInfo.InvariantCulture);

    private static void Write(Utf8JsonWriter writer, InputData? data)
    {
        switch (data)
        {
            case InputData.Text { Content: { } content } text:
                WriteContent(writer, content, text.Format);
                break;
            case InputData.Versions versions:
                writer.WriteStartArray();
                foreach (var (version, content) in versions.Items)
                {
                    writer.WriteStartObject();
                    writer.WriteNumber("version", version);
                    writer.WritePropertyName("content");
                    WriteContent(writer, content, versions.Format);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                break;
            case InputData.Entries entries:
                WriteItems(writer, entries);
                break;
            case InputData.Scores scores:
                writer.WriteStartArray();
                foreach (var score in scores.List)
                {
                    writer.WriteStartObject();
                    writer.WriteString("metric", score.Metric);
                    WriteNullableString(writer, "branch", score.Branch);
                    writer.WriteNumber("value", score.Value);
                    writer.WriteNumber("score", score.Score);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                break;
            case InputData.RunInfo run:
                writer.WriteStartObject();
                writer.WriteString("id", run.Id);
                writer.WriteString("startedAt", Time(run.StartedAt));
                writer.WriteEndObject();
                break;
            case InputData.Clock clock:
                writer.WriteStringValue(Time(clock.Now));
                break;
            case InputData.ParseFailure failure:
                if (failure.Message is null)
                {
                    writer.WriteNullValue();
                }
                else
                {
                    writer.WriteStringValue(failure.Message);
                }

                break;
            case InputData.Warnings warnings:
                writer.WriteStartArray();
                foreach (var warning in warnings.List)
                {
                    writer.WriteStartObject();
                    WriteNullableString(writer, "agent", warning.Agent);
                    WriteNullableString(writer, "path", warning.Path);
                    WriteNullableString(writer, "claim", warning.Claim);
                    writer.WriteString("reason", warning.Reason);
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                break;
            default:
                writer.WriteNullValue();
                break;
        }
    }

    /// <summary>§4.120: <c>{ label, content, runId?, startedAt?, completedAt?, status?, outcomes? }</c> per item (the run's
    /// fields for a <c>from_runs</c> list, FR-619; <c>outcomes</c> only for a <c>with_outcomes</c> list).</summary>
    private static void WriteItems(Utf8JsonWriter writer, InputData.Entries items)
    {
        writer.WriteStartArray();
        foreach (var item in items.Items)
        {
            writer.WriteStartObject();
            writer.WriteString("label", item.Label);
            writer.WritePropertyName("content");
            WriteContent(writer, item.Content, items.Format);
            if (item.Run is { } run)
            {
                // FR-619: the run the item came from.
                writer.WriteString("runId", run.RunId);
                writer.WriteString("startedAt", Time(run.StartedAt));
                if (run.CompletedAt is { } completed)
                {
                    writer.WriteString("completedAt", Time(completed));
                }
                else
                {
                    writer.WriteNull("completedAt");
                }

                writer.WriteString("status", run.Status);
            }

            if (item.Outcomes is { } outcomes)
            {
                writer.WriteStartArray("outcomes");
                foreach (var outcome in outcomes)
                {
                    writer.WriteStartObject();
                    writer.WriteString("metric", outcome.Metric);
                    WriteNullableString(writer, "branch", outcome.Branch);
                    writer.WriteNumber("value", outcome.Value);
                    if (outcome.Prediction is { } prediction)
                    {
                        writer.WriteNumber("prediction", prediction);
                    }
                    else
                    {
                        writer.WriteNull("prediction");
                    }

                    writer.WriteNumber("score", outcome.Score);
                    writer.WriteString("observedAt", Time(outcome.ObservedAt));
                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
            }

            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    private static void WriteNullableString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is null)
        {
            writer.WriteNull(name);
        }
        else
        {
            writer.WriteString(name, value);
        }
    }

    /// <summary>Content as JSON (<see cref="ArtifactFormat.Json"/>, or an object or array when the format is unknown),
    /// else as a string.</summary>
    private static void WriteContent(Utf8JsonWriter writer, string content, ArtifactFormat? format)
    {
        if (format != ArtifactFormat.Markdown && TryParse(content, out var parsed)
            && (format == ArtifactFormat.Json || parsed.ValueKind is JsonValueKind.Object or JsonValueKind.Array))
        {
            parsed.WriteTo(writer);
            return;
        }

        writer.WriteStringValue(content);
    }

    private static bool TryParse(string content, out JsonElement parsed)
    {
        try
        {
            using var document = JsonDocument.Parse(content);
            parsed = document.RootElement.Clone();
            return true;
        }
        catch (JsonException)
        {
            parsed = default;
            return false;
        }
    }
}
