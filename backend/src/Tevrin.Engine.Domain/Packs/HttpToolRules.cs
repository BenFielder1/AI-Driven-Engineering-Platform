using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Common;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>§4.107: a tool's URL template split into its fixed host and the path and query (with <c>{name}</c> placeholders,
/// in order of appearance, each once).</summary>
public sealed record HttpToolUrl(string Host, IPAddress? LiteralAddress, string PathAndQuery, IReadOnlyList<string> Placeholders);

/// <summary>§4.107: the request one call sends: the method, the absolute URL (placeholders filled and percent-encoded), the
/// host it goes to and, for a method with a body, the body JSON.</summary>
public sealed record HttpToolRequestPlan(string Method, Uri Url, string Host, IPAddress? LiteralAddress, string? Body);

/// <summary>
/// FR-455, FR-456, §4.107 (1.0.0): an HTTP tool's definition rules and how a call's request is built. Pure.
/// <list type="bullet">
/// <item><c>method</c> is <c>GET</c>, <c>POST</c>, <c>PUT</c>, <c>PATCH</c> or <c>DELETE</c>; the tier may not be below the
/// method's minimum (<see cref="MinimumTier"/>).</item>
/// <item>The URL is <c>https://&lt;fixed host&gt;[:443]/&lt;path&gt;?&lt;query&gt;</c>: no user info or fragment, no
/// placeholder in the host, and a literal address must be public (<see cref="HttpToolAddresses"/>). A <c>{name}</c> in the
/// path or query names a top-level <c>string</c>, <c>number</c>, <c>integer</c> or <c>boolean</c> property of the input
/// schema, and its value is percent-encoded.</item>
/// <item>Headers are static and may contain <c>{{secret.NAME}}</c>; <c>Host</c>, <c>Content-Length</c>,
/// <c>Transfer-Encoding</c>, <c>Connection</c>, <c>Cookie</c> and <c>Proxy-*</c> can't be set, and a credential header
/// (<see cref="IsCredentialHeader"/>) takes its value from a secret.</item>
/// <item>For <c>POST</c>, <c>PUT</c> and <c>PATCH</c> the body is the JSON of the arguments the URL doesn't use (≤ 64 KB).</item>
/// </list>
/// </summary>
public static partial class HttpToolRules
{
    public static IReadOnlyList<string> Methods { get; } = ["GET", "POST", "PUT", "PATCH", "DELETE"];

    /// <summary>§4.107 rule 4: one attempt's time limit.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public const int MaxRequestBodyBytes = 64 * 1024;
    public const int MaxResponseBytes = 256 * 1024;

    /// <summary>§4.107 rule 4: a <c>GET</c> is retried this many times on a timeout or a 5xx.</summary>
    public const int GetRetries = 2;

    public const int MaxHeaders = 20;
    public const int MaxHeaderValueLength = 2_000;
    public const int MaxUrlLength = 2_000;

    /// <summary>A tool's description (the text the model sees) is at most this many characters.</summary>
    public const int MaxDescriptionLength = 4_000;

    public const int HttpsPort = 443;

    /// <summary>The value a recorded credential header shows (§4.107 rule 6).</summary>
    public const string Redacted = "[redacted]";

    private static readonly string[] ForbiddenHeaders = ["host", "content-length", "transfer-encoding", "connection", "cookie"];

    private static readonly string[] CredentialHeaders =
        ["authorization", "x-api-key", "api-key", "apikey", "x-auth-token", "x-access-token", "x-amz-security-token", "private-token"];

    private static readonly string[] PlaceholderTypes = ["string", "number", "integer", "boolean"];

    /// <summary>§4.107: <c>read</c> for <c>GET</c>, <c>destructive</c> for <c>DELETE</c>, <c>write</c> otherwise.</summary>
    public static ToolTier MinimumTier(string method)
    {
        ArgumentNullException.ThrowIfNull(method);
        return method switch
        {
            "GET" => ToolTier.Read,
            "DELETE" => ToolTier.Destructive,
            _ => ToolTier.Write,
        };
    }

    /// <summary>Whether a call with <paramref name="method"/> sends a body.</summary>
    public static bool HasBody(string method) => method is "POST" or "PUT" or "PATCH";

    /// <summary>Whether a header's value is a credential: always taken from a secret and recorded as <see cref="Redacted"/>.</summary>
    public static bool IsCredentialHeader(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return CredentialHeaders.Contains(name.Trim(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// FR-455: every problem with a tool's method, URL, headers and tier (a <c>VALIDATION</c> error naming its field), given
    /// its input schema's JSON (whose properties the URL's placeholders name). Empty when the tool may be saved.
    /// </summary>
    public static IReadOnlyList<DomainError> CheckDefinition(
        string? method, string? url, IReadOnlyDictionary<string, string>? headers, ToolTier tier, string inputSchema)
    {
        ArgumentNullException.ThrowIfNull(inputSchema);
        var errors = new List<DomainError>();
        if (method is null || !Methods.Contains(method, StringComparer.Ordinal))
        {
            errors.Add(Invalid("method", $"Use one of {string.Join(", ", Methods)}."));
        }
        else if (tier < MinimumTier(method))
        {
            errors.Add(Invalid("tier", $"A {method} tool is at least '{MinimumTier(method).ToWire()}'."));
        }

        var (parsed, problem) = ParseUrl(url);
        if (problem is not null)
        {
            errors.Add(Invalid("url", problem));
        }
        else if (PlaceholderProblem(parsed!, inputSchema) is { } placeholders)
        {
            errors.Add(Invalid("url", placeholders));
        }

        if (HeaderProblem(headers ?? new Dictionary<string, string>()) is { } header)
        {
            errors.Add(Invalid("headers", header));
        }

        return errors;
    }

    /// <summary>§4.107: the URL template split, or why it isn't one.</summary>
    public static (HttpToolUrl? Url, string? Problem) ParseUrl(string? template)
    {
        if (string.IsNullOrWhiteSpace(template))
        {
            return (null, "A URL is required.");
        }

        if (template.Length > MaxUrlLength)
        {
            return (null, $"Use at most {MaxUrlLength} characters.");
        }

        if (!template.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return (null, "Use an https:// URL.");
        }

        if (template.Any(c => char.IsControl(c) || char.IsWhiteSpace(c)))
        {
            return (null, "A URL can't contain spaces or control characters.");
        }

        var rest = template[8..];
        var end = rest.IndexOfAny(['/', '?', '#']);
        var authority = end < 0 ? rest : rest[..end];
        var remainder = end < 0 ? "/" : rest[end..];
        if (authority.Contains('{', StringComparison.Ordinal) || authority.Contains('}', StringComparison.Ordinal))
        {
            return (null, "Placeholders are allowed in the path and query only, not the host.");
        }

        if (authority.Contains('@', StringComparison.Ordinal))
        {
            return (null, "A URL can't contain a user name or password.");
        }

        if (remainder.Contains('#', StringComparison.Ordinal))
        {
            return (null, "A URL can't have a fragment (#).");
        }

        var (host, port) = SplitAuthority(authority);
        if (port is not null && port != "443")
        {
            return (null, "Only port 443 is allowed.");
        }

        if (HostProblem(host, out var literal) is { } hostProblem)
        {
            return (null, hostProblem);
        }

        if (remainder.StartsWith('?'))
        {
            remainder = "/" + remainder;
        }

        var placeholders = new List<string>();
        var braces = remainder.Count(c => c is '{' or '}');
        foreach (Match match in Placeholder().Matches(remainder))
        {
            var name = match.Groups["name"].Value;
            if (!placeholders.Contains(name, StringComparer.Ordinal))
            {
                placeholders.Add(name);
            }

            braces -= 2;
        }

        return braces != 0
            ? (null, "A placeholder is {name}: a letter or underscore, then letters, digits or underscores.")
            : (new HttpToolUrl(host.ToLowerInvariant(), literal, remainder, placeholders), null);
    }

    /// <summary>
    /// FR-456: the request a call with <paramref name="arguments"/> (a JSON object, already checked against the input
    /// schema) sends, or a <c>VALIDATION</c> error the model gets as its result.
    /// </summary>
    public static Result<HttpToolRequestPlan> Plan(UserPackTool tool, JsonElement arguments)
    {
        ArgumentNullException.ThrowIfNull(tool);
        var (url, problem) = ParseUrl(tool.Url);
        if (url is null)
        {
            return Failure(problem!);
        }

        if (arguments.ValueKind != JsonValueKind.Object)
        {
            return Failure("The arguments must be a JSON object.");
        }

        var path = new StringBuilder();
        var last = 0;
        foreach (Match match in Placeholder().Matches(url.PathAndQuery))
        {
            var name = match.Groups["name"].Value;
            if (!arguments.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return Failure($"'{name}' is required for the URL.");
            }

            var text = value.ValueKind switch
            {
                JsonValueKind.String => value.GetString()!,
                JsonValueKind.Number => value.GetRawText(),
                JsonValueKind.True => "true",
                JsonValueKind.False => "false",
                _ => null,
            };
            if (text is null)
            {
                return Failure($"'{name}' must be text, a number or true/false.");
            }

            if (IsDotSegment(text))
            {
                return Failure($"'{name}' can't be '{text}': a URL path or query value of '.' or '..' is refused.");
            }

            path.Append(url.PathAndQuery, last, match.Index - last).Append(Uri.EscapeDataString(text));
            last = match.Index + match.Length;
        }

        path.Append(url.PathAndQuery, last, url.PathAndQuery.Length - last);
        var authority = url.LiteralAddress is { AddressFamily: System.Net.Sockets.AddressFamily.InterNetworkV6 } ? $"[{url.Host.Trim('[', ']')}]" : url.Host;
        if (!Uri.TryCreate($"https://{authority}{path}", UriKind.Absolute, out var absolute)
            || absolute.Scheme != Uri.UriSchemeHttps || absolute.Port != HttpsPort || !string.IsNullOrEmpty(absolute.UserInfo))
        {
            return Failure("The arguments don't make a valid URL.");
        }

        string? body = null;
        if (HasBody(tool.Method))
        {
            body = BodyOf(arguments, url.Placeholders);
            if (Encoding.UTF8.GetByteCount(body) > MaxRequestBodyBytes)
            {
                return Failure("The request body is larger than 64 KB.");
            }
        }

        return Result.Success(new HttpToolRequestPlan(tool.Method, absolute, url.Host.Trim('[', ']'), url.LiteralAddress, body));
    }

    /// <summary>FR-456: the headers with each <c>{{secret.NAME}}</c> replaced by its value in <paramref name="secrets"/>, or
    /// a <c>VALIDATION</c> error naming a secret with no value.</summary>
    public static Result<IReadOnlyDictionary<string, string>> ResolveHeaders(IReadOnlyDictionary<string, string> headers, IReadOnlyDictionary<string, string> secrets)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(secrets);
        var resolved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, template) in headers)
        {
            string? missing = null;
            var value = SecretReference().Replace(template, m =>
            {
                var secret = m.Groups["name"].Value;
                if (secrets.TryGetValue(secret, out var v) && !string.IsNullOrEmpty(v))
                {
                    return v;
                }

                missing ??= secret;
                return string.Empty;
            });
            if (missing is not null)
            {
                return Result.Failure<IReadOnlyDictionary<string, string>>(
                    new DomainError(EngineErrorCodes.Validation, $"The secret '{missing}' has no value; an Owner sets it on the Tools page."));
            }

            if (value.Any(char.IsControl))
            {
                return Result.Failure<IReadOnlyDictionary<string, string>>(
                    new DomainError(EngineErrorCodes.Validation, $"The header '{name}' has a control character."));
            }

            resolved[name] = value;
        }

        return Result.Success<IReadOnlyDictionary<string, string>>(resolved);
    }

    /// <summary>§4.107 rule 6: the headers as recorded: a credential header, or one naming a secret, is <see cref="Redacted"/>;
    /// any other shows its static value.</summary>
    public static IReadOnlyDictionary<string, string> RecordedHeaders(IReadOnlyDictionary<string, string> headers)
    {
        ArgumentNullException.ThrowIfNull(headers);
        return headers
            .OrderBy(h => h.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                h => h.Key,
                h => IsCredentialHeader(h.Key) || SecretReference().IsMatch(h.Value) ? Redacted : h.Value,
                StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Whether <paramref name="name"/> is a valid pack secret name (<c>{{secret.NAME}}</c>).</summary>
    public static bool IsSecretName(string? name) => name is not null && SecretName().IsMatch(name);

    private static string BodyOf(JsonElement arguments, IReadOnlyList<string> used)
    {
        using var buffer = new MemoryStream();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            foreach (var property in arguments.EnumerateObject().Where(p => !used.Contains(p.Name, StringComparer.Ordinal)))
            {
                property.WriteTo(writer);
            }

            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.ToArray());
    }

    private static (string Host, string? Port) SplitAuthority(string authority)
    {
        if (authority.StartsWith('['))
        {
            var close = authority.IndexOf(']', StringComparison.Ordinal);
            if (close < 0)
            {
                return (authority, null);
            }

            var after = authority[(close + 1)..];
            return (authority[..(close + 1)], after.StartsWith(':') ? after[1..] : after.Length == 0 ? null : after);
        }

        var colon = authority.LastIndexOf(':');
        return colon < 0 ? (authority, null) : (authority[..colon], authority[(colon + 1)..]);
    }

    private static string? HostProblem(string host, out IPAddress? literal)
    {
        literal = null;
        if (host.Length == 0)
        {
            return "The URL needs a host.";
        }

        var bare = host.StartsWith('[') && host.EndsWith(']') ? host[1..^1] : host;
        if (IPAddress.TryParse(bare, out var address) && (host.StartsWith('[') || !bare.Contains(':', StringComparison.Ordinal)))
        {
            literal = address;
            return HttpToolAddresses.IsPublic(address) ? null : "The URL's address isn't public (§4.107); a tool may call public addresses only.";
        }

        if (host.StartsWith('[') || Uri.CheckHostName(host) != UriHostNameType.Dns || !HostName().IsMatch(host))
        {
            return "The URL's host isn't a valid host name.";
        }

        var name = host.TrimEnd('.').ToLowerInvariant();
        return name == "localhost" || name.EndsWith(".localhost", StringComparison.Ordinal)
            ? "The URL's host isn't public (§4.107); a tool may call public addresses only."
            : null;
    }

    private static string? PlaceholderProblem(HttpToolUrl url, string inputSchema)
    {
        if (url.Placeholders.Count == 0)
        {
            return null;
        }

        JsonElement properties;
        try
        {
            using var document = JsonDocument.Parse(inputSchema);
            properties = document.RootElement is { ValueKind: JsonValueKind.Object } root
                && root.TryGetProperty("properties", out var p) && p.ValueKind == JsonValueKind.Object
                    ? p.Clone()
                    : default;
        }
        catch (JsonException)
        {
            properties = default;
        }

        foreach (var name in url.Placeholders)
        {
            if (properties.ValueKind != JsonValueKind.Object || !properties.TryGetProperty(name, out var property))
            {
                return $"The placeholder {{{name}}} isn't a property of the input schema.";
            }

            if (property.ValueKind != JsonValueKind.Object || !property.TryGetProperty("type", out var type)
                || type.ValueKind != JsonValueKind.String || !PlaceholderTypes.Contains(type.GetString(), StringComparer.Ordinal))
            {
                return $"The placeholder {{{name}}} must name a string, number, integer or boolean property.";
            }
        }

        return null;
    }

    private static string? HeaderProblem(IReadOnlyDictionary<string, string> headers)
    {
        if (headers.Count > MaxHeaders)
        {
            return $"A tool can set at most {MaxHeaders} headers.";
        }

        foreach (var (name, value) in headers)
        {
            if (!HeaderName().IsMatch(name))
            {
                return $"'{name}' isn't a valid header name.";
            }

            if (ForbiddenHeaders.Contains(name, StringComparer.OrdinalIgnoreCase) || name.StartsWith("proxy-", StringComparison.OrdinalIgnoreCase))
            {
                return $"The header '{name}' can't be set.";
            }

            if (value is null || value.Length > MaxHeaderValueLength || value.Any(char.IsControl))
            {
                return $"The header '{name}' needs a value of at most {MaxHeaderValueLength} characters, with no line breaks.";
            }

            if (SecretReference().Replace(value, string.Empty).Contains("{{secret", StringComparison.OrdinalIgnoreCase))
            {
                return $"The header '{name}' names a secret as {{{{secret.NAME}}}}: letters, digits and underscores.";
            }

            if (IsCredentialHeader(name) && !SecretReference().IsMatch(value))
            {
                return $"The header '{name}' is a credential: take its value from a pack secret, e.g. 'Bearer {{{{secret.TOKEN}}}}'.";
            }
        }

        return null;
    }

    /// <summary>FR-516: why a data source may not set header <paramref name="name"/> (an invalid name, or one §4.107 rule 3's
    /// list forbids), or <c>null</c>.</summary>
    public static string? HeaderNameProblem(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!HeaderName().IsMatch(name))
        {
            return $"'{name}' isn't a valid header name.";
        }

        return ForbiddenHeaders.Contains(name, StringComparer.OrdinalIgnoreCase) || name.StartsWith("proxy-", StringComparison.OrdinalIgnoreCase)
            ? $"The header '{name}' can't be set."
            : null;
    }

    /// <summary>FR-516: the <c>{name}</c> placeholders of <paramref name="template"/> (in order of appearance, each once).</summary>
    public static IReadOnlyList<string> PlaceholdersOf(string template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return [.. Placeholder().Matches(template).Select(m => m.Groups["name"].Value).Distinct(StringComparer.Ordinal)];
    }

    /// <summary>§4.120, §4.107: a value of <c>.</c> or <c>..</c>, which percent-encoding leaves as is and a URL would read as a
    /// path segment; a placeholder may not take one.</summary>
    public static bool IsDotSegment(string value) => value is "." or "..";

    /// <summary>FR-516: <paramref name="template"/> with each <c>{name}</c> replaced by its percent-encoded value from
    /// <paramref name="values"/>, or the first placeholder with no value.</summary>
    public static (string? Filled, string? Missing) Fill(string template, IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        string? missing = null;
        var filled = Placeholder().Replace(template, m =>
        {
            if (values.TryGetValue(m.Groups["name"].Value, out var value))
            {
                return Uri.EscapeDataString(value);
            }

            missing ??= m.Groups["name"].Value;
            return string.Empty;
        });
        return missing is null ? (filled, null) : (null, missing);
    }

    private static Result<HttpToolRequestPlan> Failure(string message) =>
        Result.Failure<HttpToolRequestPlan>(new DomainError(EngineErrorCodes.Validation, message));

    private static DomainError Invalid(string field, string message) => new(EngineErrorCodes.Validation, message) { Field = field };

    [GeneratedRegex(@"\{(?<name>[A-Za-z_][A-Za-z0-9_]{0,63})\}", RegexOptions.CultureInvariant)]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"\{\{secret\.(?<name>[A-Za-z_][A-Za-z0-9_]*)\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex SecretReference();

    [GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]{0,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex SecretName();

    [GeneratedRegex(@"^[A-Za-z0-9!#$%&'*+.^_`|~-]{1,100}$", RegexOptions.CultureInvariant)]
    private static partial Regex HeaderName();

    [GeneratedRegex(@"^[A-Za-z0-9.-]{1,253}$", RegexOptions.CultureInvariant)]
    private static partial Regex HostName();
}
