using System.Text.Json.Serialization;
using Tevrin.Domain.Common;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Stack;

public static partial class StackProfile
{
    // ---------------------------------------------------------------- raw JSON

    private static Result<T> Invalid<T>(string field, string message) =>
        Result.Failure<T>(ValidationError([new StackInputError(field, message)]));

    private static DomainError ValidationError(IReadOnlyList<StackInputError> errors) =>
        new(ErrorCodes.Validation, "The stack profile is invalid.") { Details = [.. errors.Select(e => e.ToString())] };

    private static StackProfileDocument? ToDocument(RawDocument raw, List<StackInputError> errors)
    {
        if (raw.Layers is null)
        {
            errors.Add(new StackInputError("layers", "is required."));
            return null;
        }

        StackProfileLayer Layer(RawLayer? value, string name)
        {
            if (value is null)
            {
                errors.Add(new StackInputError($"layers.{name}", "is required."));
                return StackProfileLayer.Unknown;
            }

            var status = StackProfileLayerStatus.Unknown;
            if (!EnumStrings.TryParse(value.Status, out status))
            {
                errors.Add(new StackInputError($"layers.{name}.status", $"must be one of {string.Join(", ", EnumStrings.Values<StackProfileLayerStatus>())}."));
            }

            StackProfileConfidence? confidence = null;
            if (value.Confidence is { } c)
            {
                if (EnumStrings.TryParse<StackProfileConfidence>(c, out var parsed))
                {
                    confidence = parsed;
                }
                else
                {
                    errors.Add(new StackInputError($"layers.{name}.confidence", $"must be one of {string.Join(", ", EnumStrings.Values<StackProfileConfidence>())}."));
                }
            }

            return new StackProfileLayer
            {
                Option = Blank(value.Option),
                Path = Blank(value.Path),
                Mode = Blank(value.Mode),
                Status = status,
                Confidence = confidence,
                Technology = Blank(value.Technology),
                Evidence = Evidence(value.Evidence, $"layers.{name}.evidence"),
                Candidates = [.. (value.Candidates ?? []).Select((x, i) => x is null || string.IsNullOrWhiteSpace(x.Option)
                    ? Missing<StackProfileCandidate>($"layers.{name}.candidates[{i}].option")
                    : new StackProfileCandidate(x.Option.Trim(), Blank(x.Path), x.Source?.Trim() ?? AgentSource, Evidence(x.Evidence, $"layers.{name}.candidates[{i}].evidence")))
                    .OfType<StackProfileCandidate>()],
            };
        }

        IReadOnlyList<StackProfileEvidence> Evidence(IReadOnlyList<RawEvidence?>? items, string field) =>
            [.. (items ?? []).Select((e, i) => e is null || string.IsNullOrWhiteSpace(e.File)
                ? Missing<StackProfileEvidence>($"{field}[{i}].file")
                : new StackProfileEvidence(e.File.Trim(), e.Text?.Trim() ?? string.Empty)).OfType<StackProfileEvidence>()];

        T? Missing<T>(string field)
            where T : class
        {
            errors.Add(new StackInputError(field, "is required."));
            return null;
        }

        var layers = new StackProfileLayers(
            Layer(raw.Layers.Frontend, StackLayers.Frontend),
            Layer(raw.Layers.Backend, StackLayers.Backend),
            Layer(raw.Layers.Data, StackLayers.Data),
            Layer(raw.Layers.Vcs, StackLayers.Vcs));
        var hosts = raw.Hosts is { } h
            ? new StackProfileHosts
            {
                FrontendHost = Host(h.FrontendHost),
                BackendHost = Host(h.BackendHost),
                DatabaseHost = Host(h.DatabaseHost),
                Local = Blank(h.Local),
                OriginModel = Blank(h.OriginModel),
                SeparateParts = [.. (h.SeparateParts ?? []).OfType<string>().Select(p => p.Trim())],
                Detected = [.. (h.Detected ?? []).OfType<string>().Select(p => p.Trim())],
            }
            : StackProfileHosts.Empty;
        return new StackProfileDocument
        {
            SchemaVersion = raw.SchemaVersion ?? 0,
            BaseCommitSha = Blank(raw.BaseCommitSha),
            Generalist = raw.Generalist ?? false,
            Layers = layers,
            Hosts = hosts,
            Structure = [.. (raw.Structure ?? []).Select((s, i) => s is null || string.IsNullOrWhiteSpace(s.Path)
                ? Missing<StackProfileStructureEntry>($"structure[{i}].path")
                : new StackProfileStructureEntry(s.Path.Trim(), s.Role?.Trim() ?? string.Empty, s.Note?.Trim() ?? string.Empty)).OfType<StackProfileStructureEntry>()],
            Questions = [.. (raw.Questions ?? []).Select((q, i) => q is null
                ? Missing<StackProfileQuestion>($"questions[{i}]")
                : new StackProfileQuestion(q.Layer?.Trim() ?? string.Empty, q.Text?.Trim() ?? string.Empty)).OfType<StackProfileQuestion>()],
            Recommendation = ToRecommendation(raw.Recommendation),
        };
    }

    /// <summary>A host value: <c>none</c> and blank are None (<c>null</c>).</summary>
    private static string? Host(string? value) => Blank(value) is { } v && v != StackIds.None ? v : null;

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static RawDocument ToRaw(StackProfileDocument d)
    {
        static List<RawEvidence?> Evidence(IReadOnlyList<StackProfileEvidence> e) => [.. e.Select(x => new RawEvidence { File = x.File, Text = x.Text })];
        static RawLayer Layer(StackProfileLayer l, bool hasPath) => new()
        {
            Option = l.Option,
            Path = hasPath ? l.Path : null,
            Mode = l.Mode,
            Status = l.Status.ToWire(),
            Confidence = l.Confidence?.ToWire(),
            Technology = l.Technology,
            Evidence = Evidence(l.Evidence),
            Candidates = l.Candidates.Count == 0 ? null : [.. l.Candidates.Select(c => new RawCandidate { Option = c.Option, Path = c.Path, Source = c.Source, Evidence = Evidence(c.Evidence) })],
        };

        return new RawDocument
        {
            SchemaVersion = d.SchemaVersion,
            BaseCommitSha = d.BaseCommitSha,
            Generalist = d.Generalist,
            Layers = new RawLayers
            {
                Frontend = Layer(d.Layers.Frontend, true),
                Backend = Layer(d.Layers.Backend, true),
                Data = Layer(d.Layers.Data, false),
                Vcs = Layer(d.Layers.Vcs, false),
            },
            Hosts = new RawHosts
            {
                FrontendHost = d.Hosts.FrontendHost,
                BackendHost = d.Hosts.BackendHost,
                DatabaseHost = d.Hosts.DatabaseHost,
                Local = d.Hosts.Local,
                OriginModel = d.Hosts.OriginModel,
                SeparateParts = [.. d.Hosts.SeparateParts],
                Detected = [.. d.Hosts.Detected],
            },
            Structure = [.. d.Structure.Select(s => new RawStructure { Path = s.Path, Role = s.Role, Note = s.Note })],
            Questions = [.. d.Questions.Select(q => new RawQuestion { Layer = q.Layer, Text = q.Text })],
            Recommendation = ToRaw(d.Recommendation),
        };
    }

    // The block's JSON shape: every member optional on read, so a malformed profile gives field errors, not an exception.
    private sealed class RawDocument
    {
        public int? SchemaVersion { get; set; }

        public string? BaseCommitSha { get; set; }

        public bool? Generalist { get; set; }

        public RawLayers? Layers { get; set; }

        public RawHosts? Hosts { get; set; }

        public List<RawStructure?>? Structure { get; set; }

        public List<RawQuestion?>? Questions { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public RawRecommendation? Recommendation { get; set; }
    }

    private sealed class RawLayers
    {
        public RawLayer? Frontend { get; set; }

        public RawLayer? Backend { get; set; }

        public RawLayer? Data { get; set; }

        public RawLayer? Vcs { get; set; }
    }

    private sealed class RawLayer
    {
        public string? Option { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Path { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Mode { get; set; }

        public string? Status { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Confidence { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public string? Technology { get; set; }

        public List<RawEvidence?>? Evidence { get; set; }

        [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        public List<RawCandidate?>? Candidates { get; set; }
    }

    private sealed class RawEvidence
    {
        public string? File { get; set; }

        public string? Text { get; set; }
    }

    private sealed class RawCandidate
    {
        public string? Option { get; set; }

        public string? Path { get; set; }

        public string? Source { get; set; }

        public List<RawEvidence?>? Evidence { get; set; }
    }

    private sealed class RawHosts
    {
        public string? FrontendHost { get; set; }

        public string? BackendHost { get; set; }

        public string? DatabaseHost { get; set; }

        public string? Local { get; set; }

        public string? OriginModel { get; set; }

        public List<string?>? SeparateParts { get; set; }

        public List<string?>? Detected { get; set; }
    }

    private sealed class RawStructure
    {
        public string? Path { get; set; }

        public string? Role { get; set; }

        public string? Note { get; set; }
    }

    private sealed class RawQuestion
    {
        public string? Layer { get; set; }

        public string? Text { get; set; }
    }
}
