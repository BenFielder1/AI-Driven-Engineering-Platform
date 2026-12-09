using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;
using Tevrin.Engine.Domain.Rules;
using Tevrin.Platform.Domain.Access;

namespace Tevrin.Platform.Domain.Packs;

/// <summary>An input artefact of a published pipeline: its key, title, format and, for a <c>json</c> one, its JSON Schema.</summary>
public sealed record ListingInput(string Key, string Title, ArtifactFormat Format, string? Schema);

/// <summary>A gate of a published pipeline: the stage it is on, its type and description.</summary>
public sealed record ListingGate(string Stage, string StageTitle, string Type, string? Description);

/// <summary>A published pipeline: its marketplace id (<c>&lt;slug&gt;.&lt;key&gt;</c>), key, title, inputs and gates.</summary>
public sealed record ListingPipeline(string Id, string Key, string Title, IReadOnlyList<ListingInput> Inputs, IReadOnlyList<ListingGate> Gates);

/// <summary>FR-522: a secret the version uses or declares: who provides it and the hosts it is sent to (never a value).</summary>
public sealed record ListingSecret(string Name, string? Description, UserPackSecretProvider ProvidedBy, IReadOnlyList<string> Hosts);

/// <summary>
/// FR-480: what a listing shows that the publisher doesn't write: the scope, the pipelines with their inputs' schemas and
/// gates, the hosts its tools and data sources call and its secrets.
/// </summary>
public sealed record ListingDetail(
    string Scope,
    IReadOnlyList<ListingPipeline> Pipelines,
    IReadOnlyList<string> Hosts,
    IReadOnlyList<ListingSecret> Secrets)
{
    /// <summary>FR-480: the disclosure line, e.g. "Sends data to: api.acme.test"; <c>null</c> when it calls no host.</summary>
    public string? SendsDataTo => PackListingDetail.Disclosure(Hosts);
}

/// <summary>
/// FR-480, FR-522 (1.0.0): derives a listing's detail from a published version's snapshot (pure; the host loads the
/// version). Nothing here is written by the publisher, so a listing can't hide what the pack does: every pipeline with
/// each input's schema and every gate, the scope <c>pack:&lt;slug&gt;</c>, every host a tool's URL or a data source's
/// fixed base calls, and every secret with who provides it and the hosts it is sent to. A secret named by a tool or data
/// source but not declared is the publisher's (FR-522's default).
/// </summary>
public static class PackListingDetail
{
    /// <summary>The prefix of the disclosure line.</summary>
    public const string DisclosurePrefix = "Sends data to: ";

    /// <param name="slug">The pack's slug.</param>
    /// <param name="pipelines">The version's pipelines (their id is their key, §4.105's builder id).</param>
    /// <param name="schemas">The version's <c>json</c> templates' schemas, by schema name (<c>&lt;key&gt;.schema.json</c>).</param>
    /// <param name="tools">The version's HTTP tools.</param>
    /// <param name="rules">The version's rules (only data sources call hosts).</param>
    /// <param name="secrets">The version's declared secrets.</param>
    public static ListingDetail Build(
        string slug,
        IEnumerable<PipelineDefinition> pipelines,
        IReadOnlyDictionary<string, string> schemas,
        IEnumerable<UserPackTool> tools,
        IEnumerable<RuleDefinition> rules,
        IEnumerable<UserPackSecret> secrets)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(slug);
        ArgumentNullException.ThrowIfNull(pipelines);
        ArgumentNullException.ThrowIfNull(schemas);
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(secrets);

        var calls = Calls(tools, rules);
        var hosts = calls.Select(c => c.Host).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        var listed = Secrets(calls, secrets);

        var published = pipelines
            .OrderBy(p => p.Pipeline, StringComparer.Ordinal)
            .Select(p => new ListingPipeline(
                PackKeys.PipelineId(slug, p.Pipeline),
                p.Pipeline,
                p.Title,
                [.. p.Artifacts.Where(a => a.Input).OrderBy(a => a.Key, StringComparer.Ordinal)
                    .Select(a => new ListingInput(a.Key, a.Title, a.Format, a.Schema is { } name ? schemas.GetValueOrDefault(name) : null))],
                [.. p.AllStages.Where(s => s.Gate is not null)
                    .Select(s => new ListingGate(s.Id, s.Title, s.Gate!.Type, s.Gate.Description))]))
            .ToList();

        return new ListingDetail(ScopeRequestRules.PackScope(slug), published, hosts, listed);
    }

    /// <summary>
    /// FR-522, §4.122: every secret a version declares or uses, with who provides it (an undeclared one is the
    /// publisher's) and its hosts: the hosts of every use of it in the version (a tool's URL, a data source's fixed base).
    /// </summary>
    public static IReadOnlyList<ListingSecret> Secrets(IEnumerable<UserPackTool> tools, IEnumerable<RuleDefinition> rules, IEnumerable<UserPackSecret> secrets)
    {
        ArgumentNullException.ThrowIfNull(tools);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(secrets);
        return Secrets(Calls(tools, rules), secrets);
    }

    /// <summary>Each call: the host it reaches and the secrets it sends there.</summary>
    private static List<(string? Host, IReadOnlyList<string> Secrets)> Calls(IEnumerable<UserPackTool> tools, IEnumerable<RuleDefinition> rules) =>
        [.. tools.Select(t => (Host: PackSecretHosts.HostOf(t.Url), Secrets: t.SecretNames))
            .Concat(rules.OfType<FetchRule>().Select(f => (Host: f.Base.Url is { } url ? PackSecretHosts.HostOf(url) : null, Secrets: f.SecretNames)))];

    private static List<ListingSecret> Secrets(List<(string? Host, IReadOnlyList<string> Secrets)> calls, IEnumerable<UserPackSecret> secrets)
    {
        var declared = secrets.GroupBy(s => s.Name, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var names = declared.Keys.Concat(calls.SelectMany(c => c.Secrets)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        return [.. names.Select(name =>
        {
            var secret = declared.GetValueOrDefault(name);
            var sentTo = calls.Where(c => c.Secrets.Contains(name, StringComparer.Ordinal)).Select(c => c.Host).OfType<string>()
                .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
            return new ListingSecret(name, secret?.Description, secret?.ProvidedBy ?? UserPackSecretProvider.Publisher, sentTo);
        })];
    }

    /// <summary>FR-480: "Sends data to: a, b" over <paramref name="hosts"/>, or <c>null</c> when there are none.</summary>
    public static string? Disclosure(IReadOnlyList<string> hosts)
    {
        ArgumentNullException.ThrowIfNull(hosts);
        return hosts.Count == 0 ? null : DisclosurePrefix + string.Join(", ", hosts);
    }
}
