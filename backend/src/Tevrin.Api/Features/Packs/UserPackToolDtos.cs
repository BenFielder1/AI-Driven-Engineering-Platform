using System.Text.Json;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Api.Features.Packs;

// FR-455–FR-457 (1.0.0, M91): a user pack's HTTP tools, its secrets and the tool test. No response ever holds a secret value.

/// <summary>
/// FR-455, §4.107: an HTTP tool. <c>inputSchema</c> is a JSON Schema (draft 2020-12) object; <c>method</c> is <c>GET</c>,
/// <c>POST</c>, <c>PUT</c>, <c>PATCH</c> or <c>DELETE</c>; <c>url</c> an https URL template whose <c>{name}</c> placeholders
/// name input properties; <c>headers</c> static values that may name pack secrets as <c>{{secret.NAME}}</c> (never their
/// values). <c>secretNames</c> are the secrets the headers name; <c>usedByAgents</c> the pack's agents that may call it.
/// </summary>
public sealed record PackToolDto(
    string Key,
    string Title,
    string Description,
    JsonElement InputSchema,
    string Method,
    string Url,
    IReadOnlyDictionary<string, string> Headers,
    ToolTier Tier,
    IReadOnlyList<string> SecretNames,
    IReadOnlyList<string> UsedByAgents,
    uint Version);

/// <summary>FR-455: a new tool (key: lower-case kebab, 3–40 characters). <c>tier</c> defaults to the method's minimum
/// (<c>read</c> for GET, <c>destructive</c> for DELETE, else <c>write</c>) and may be raised, never lowered.</summary>
public sealed record CreatePackToolRequest(
    string? Key,
    string? Title,
    string? Description,
    JsonElement? InputSchema,
    string? Method,
    string? Url,
    IReadOnlyDictionary<string, string>? Headers,
    ToolTier? Tier);

/// <summary>FR-455: replace a tool's fields; the key is the route's.</summary>
public sealed record UpdatePackToolRequest(
    string? Title,
    string? Description,
    JsonElement? InputSchema,
    string? Method,
    string? Url,
    IReadOnlyDictionary<string, string>? Headers,
    ToolTier? Tier,
    uint Version);

/// <summary>
/// FR-455: a pack secret, without its value. <c>hasValue</c> says whether an Owner has set one; <c>last4</c> (its last 4
/// characters) is shown to Owners only. A secret a tool names but nobody has set is listed with <c>hasValue: false</c> and
/// no <c>updatedAt</c>. <c>usedBy</c> are the tools whose headers name it. <c>providedBy</c> is <c>publisher</c> until
/// consumer-provided secrets arrive (FR-522). §4.122: <c>confirmedHosts</c> are the hosts the value may be sent to;
/// <c>unconfirmedHosts</c> the hosts its tools send it to now that aren't confirmed (a call there is refused with
/// <c>SECRET_REQUIRED</c> until an Owner confirms it).
/// </summary>
public sealed record PackSecretDto(
    string Name,
    string? Description,
    PackSecretProvider ProvidedBy,
    bool HasValue,
    string? Last4,
    DateTimeOffset? UpdatedAt,
    IReadOnlyList<string> UsedBy,
    IReadOnlyList<string> ConfirmedHosts,
    IReadOnlyList<string> UnconfirmedHosts);

/// <summary>FR-455: set (or replace) a secret's value (1–4,000 characters, no control characters); the description is
/// kept when omitted.</summary>
public sealed record SetPackSecretRequest(string? Value, string? Description);

/// <summary>FR-455, FR-522, §4.122: describe a secret, say who provides it (<c>publisher</c>, <c>either</c> or
/// <c>consumer</c>; a data source's <c>base</c> secret must be <c>publisher</c>) and, when
/// <c>confirmedHosts</c> is given, replace the hosts its value may be sent to (at most 20).</summary>
public sealed record UpdatePackSecretRequest(string? Description, PackSecretProvider? ProvidedBy)
{
    /// <summary>§4.122: when given, the hosts the value may be sent to (replacing the confirmed ones); optional.</summary>
    public IReadOnlyList<string>? ConfirmedHosts { get; init; }
}

/// <summary>FR-457: a test call with sample <c>arguments</c> (a JSON object). A <c>destructive</c> tool's test needs
/// <c>confirm: true</c>.</summary>
public sealed record TestPackToolRequest(JsonElement? Arguments, bool Confirm);

/// <summary>FR-457: the request a test sent, as recorded: credential headers and secrets are <c>[redacted]</c>.</summary>
public sealed record PackToolCallDto(string Method, string Url, IReadOnlyDictionary<string, string> Headers);

/// <summary>
/// FR-457: a test call's outcome. A response has its <c>status</c> and the first 4,000 characters of its body
/// (<c>truncated</c> when longer), redacted; a call that failed without being blocked has an <c>errorCode</c>
/// (<c>TIMEOUT</c>, <c>UNREACHABLE</c>, <c>TOOL_RESPONSE_TOO_LARGE</c>) and a <c>message</c>.
/// </summary>
public sealed record PackToolTestResultDto(
    int? Status,
    long DurationMs,
    string? ContentType,
    string? Body,
    bool Truncated,
    string? ErrorCode,
    string? Message,
    PackToolCallDto Request);
