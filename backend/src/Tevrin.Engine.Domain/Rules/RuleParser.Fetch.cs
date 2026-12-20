using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Tevrin.Engine.Domain.Packs;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Engine.Domain.Rules;

/// <summary>
/// FR-516, FR-517 (1.0.0, §4.120): reading a data source: <c>{ inputs?, base, requests: [{ name, path, params?, headers?,
/// not_found? }] (1–3), shape?, format?, error_codes? }</c>.
/// <list type="bullet">
/// <item><c>base</c> is a fixed <c>https://host</c> URL (port 443, no user info, query or placeholder; a literal address
/// must be public), or, in an official pack, <c>secret("NAME")</c>, so an operator can point it at another base URL. The
/// host never comes from a run's data.</item>
/// <item>A request's <c>path</c> starts with <c>/</c>; its <c>{name}</c> placeholders (path and query only) are filled from
/// <c>params</c> (formulas over the inputs and the earlier responses), percent-encoded. Every placeholder needs a param.</item>
/// <item>A header value is <c>secret("NAME")</c> or fixed text; §4.107's forbidden headers can't be set, and a credential
/// header takes a secret.</item>
/// <item><c>not_found</c> lists the statuses (400–599) that mean "not found" (<c>FETCH_NOT_FOUND</c>).</item>
/// <item><c>shape</c> is an output tree over the inputs and every response; <c>format</c> is <c>indented</c> (default) or
/// <c>compact</c>.</item>
/// <item><c>error_codes: { not_found, unavailable }</c> maps the failures to an official pack's own codes (FR-517).</item>
/// <item>FR-619 (1.1.0, §4.130): a request may have its own <c>base</c> (another fixed host, so one data source reaches
/// several) and a <c>fallback: { path, params?, headers?, not_found?, base? }</c>, sent instead when it answers one of its
/// <c>not_found</c> statuses; the fallback's response takes the request's name. <c>fail_when: { when, message, error? }</c>
/// (FR-620: or a list of 1 to 5 of them, checked in order, the first that holds failing the stage)
/// fails the stage after the requests (over the inputs and responses) with the message, as <c>error: unavailable</c>
/// (the default) or <c>not_found</c>.</item>
/// </list>
/// A user pack's rule with <c>error_codes</c> or a secret <c>base</c> is <c>DEF_USER_PACK_FIELD</c>.
/// </summary>
public static partial class RuleParser
{
    /// <summary>FR-516: the most requests one data source makes.</summary>
    public const int MaxRequests = 3;

    /// <summary>FR-620: the most entries a data source's <c>fail_when</c> list has.</summary>
    public const int MaxFailWhen = 5;

    /// <summary>The most headers one request sets.</summary>
    public const int MaxRequestHeaders = 20;

    private static readonly string[] FetchKeys = ["key", "type", "inputs", "base", "requests", "shape", "format", "error_codes", "fail_when"];

    private static readonly string[] RequestKeys = ["name", "path", "params", "headers", "not_found", "base", "fallback"];

    private static readonly string[] FallbackKeys = ["path", "params", "headers", "not_found", "base"];

    /// <summary>The secret named by <c>secret("NAME")</c>, or <c>null</c> when <paramref name="text"/> isn't that form.</summary>
    public static string? SecretOf(string? text) =>
        text is not null && SecretCall().Match(text) is { Success: true } m ? m.Groups["name"].Value : null;

    private static FetchRule? ReadFetch(string key, JsonElement definition, RuleOrigin origin, List<RuleDiagnostic> errors)
    {
        var reader = new DefinitionReader(errors);
        reader.UnknownKeys(definition, FetchKeys, "a data source");
        var inputs = definition.TryGetProperty("inputs", out var i) && i.ValueKind != JsonValueKind.Null ? RuleInputsJson.Parse(i, "inputs", errors) : null;
        var scope = new ScopeNames(inputs);
        reader.Scope = scope;
        var fetchBase = ReadBase(reader, definition, "base", origin, errors);
        var requests = new List<FetchRequest>();
        if (!definition.TryGetProperty("requests", out var list) || list.ValueKind != JsonValueKind.Array || list.GetArrayLength() is 0 or > MaxRequests)
        {
            reader.Error("requests", $"A data source makes 1 to {MaxRequests} requests: a list of {{ name, path, params, headers, not_found }}.");
        }
        else
        {
            var index = 0;
            foreach (var item in list.EnumerateArray())
            {
                if (ReadRequest(reader, item, string.Create(CultureInfo.InvariantCulture, $"requests[{index++}]"), scope, origin, errors) is { } request)
                {
                    requests.Add(request);
                }
            }
        }

        List<FetchFailWhen> failWhen = [];
        if (definition.TryGetProperty("fail_when", out var fw) && fw.ValueKind != JsonValueKind.Null)
        {
            failWhen = ReadFetchFailures(reader, fw, scope);
        }

        RuleOutputNode? shape = null;
        if (definition.TryGetProperty("shape", out var s) && s.ValueKind != JsonValueKind.Null)
        {
            shape = reader.Tree(s, "shape", scope.Names);
        }

        var format = reader.Format(definition, "format");
        FetchErrorCodes? codes = null;
        if (definition.TryGetProperty("error_codes", out var e) && e.ValueKind != JsonValueKind.Null)
        {
            codes = origin == RuleOrigin.Official ? ReadErrorCodes(reader, e) : UserField<FetchErrorCodes>(errors, "error_codes",
                "A user pack's data source can't map its failures to its own codes; they are FETCH_NOT_FOUND and FETCH_UNAVAILABLE.");
        }

        return reader.Failed || fetchBase is null ? null : new FetchRule(key, fetchBase, requests)
        {
            Inputs = inputs,
            Shape = shape,
            Format = format,
            ErrorCodes = codes,
            FailWhen = failWhen,
            PlaceNames = scope.PlaceNamesRead(),
        };
    }

    /// <summary>FR-619, FR-620: <c>fail_when</c>, one <c>{ when, message, error? }</c> or a list of 1 to
    /// <see cref="MaxFailWhen"/> of them (each problem's path is <c>fail_when[i].…</c>).</summary>
    private static List<FetchFailWhen> ReadFetchFailures(DefinitionReader reader, JsonElement failures, ScopeNames scope)
    {
        if (failures.ValueKind != JsonValueKind.Array)
        {
            return ReadFetchFailure(reader, failures, "fail_when", scope) is { } one ? [one] : [];
        }

        if (failures.GetArrayLength() is 0 or > MaxFailWhen)
        {
            reader.Error("fail_when", $"'fail_when' is one {{ when, message, error }} or a list of 1 to {MaxFailWhen} of them.");
            return [];
        }

        var list = new List<FetchFailWhen>();
        var index = 0;
        foreach (var item in failures.EnumerateArray())
        {
            if (ReadFetchFailure(reader, item, string.Create(CultureInfo.InvariantCulture, $"fail_when[{index++}]"), scope) is { } failure)
            {
                list.Add(failure);
            }
        }

        return list;
    }

    /// <summary>FR-619: one <c>{ when, message, error? }</c> at <paramref name="at"/>.</summary>
    private static FetchFailWhen? ReadFetchFailure(DefinitionReader reader, JsonElement failure, string at, ScopeNames scope)
    {
        if (failure.ValueKind != JsonValueKind.Object)
        {
            reader.Error(at, $"'{at}' is a mapping: {{ when, message, error }}.");
            return null;
        }

        reader.UnknownKeys(failure, ["when", "message", "error"], $"'{at}'", at + ".");
        var when = failure.TryGetProperty("when", out var w) && w.ValueKind != JsonValueKind.Null
            ? reader.Formula(w, at + ".when", scope.Names)
            : reader.Missing(at + ".when", "'when' is required: the condition that fails the stage.");
        MessageTemplate? message = null;
        if (failure.TryGetProperty("message", out var m))
        {
            message = reader.Message(m, at + ".message", scope.Names);
        }
        else
        {
            reader.Error(at + ".message", "'message' is required: the stage error's text.");
        }

        var error = FetchFailure.Unavailable;
        if (failure.TryGetProperty("error", out var e) && e.ValueKind != JsonValueKind.Null
            && (e.ValueKind != JsonValueKind.String || !Common.EnumStrings.TryParse(e.GetString(), out error)))
        {
            reader.Error(at + ".error", "'error' is unavailable or not_found.");
        }

        return when is null || message is null ? null : new FetchFailWhen(when, message, error) { At = at };
    }

    private static FetchBase? ReadBase(DefinitionReader reader, JsonElement definition, string path, RuleOrigin origin, List<RuleDiagnostic> errors)
    {
        if (!definition.TryGetProperty("base", out var b) || b.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(b.GetString()))
        {
            reader.Error(path, "'base' is required: a fixed https://host URL, or secret(\"NAME\") in an official pack.");
            return null;
        }

        var text = b.GetString()!.Trim();
        if (text.StartsWith("secret(", StringComparison.Ordinal))
        {
            if (SecretOf(text) is not { } secret)
            {
                reader.Error(path, "A secret base is written secret(\"NAME\"): letters, digits and underscores.");
                return null;
            }

            return origin == RuleOrigin.Official
                ? new FetchBase(null, secret)
                : UserField<FetchBase>(errors, path, "A user pack's data source has a fixed https:// base; only an official pack's data source may take its base from secret(\"NAME\"), so a user pack's hosts can be confirmed.");
        }

        var (url, problem) = HttpToolRules.ParseUrl(text);
        if (url is null)
        {
            reader.Error(path, problem!);
            return null;
        }

        if (url.Placeholders.Count > 0 || url.PathAndQuery.Contains('?', StringComparison.Ordinal))
        {
            reader.Error(path, "'base' is a fixed URL: no placeholders or query; requests add the path.");
            return null;
        }

        return new FetchBase(text.TrimEnd('/'), null);
    }

    private static FetchRequest? ReadRequest(DefinitionReader reader, JsonElement item, string path, ScopeNames scope, RuleOrigin origin, List<RuleDiagnostic> errors)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            reader.Error(path, "A request is { name, path, params, headers, not_found, base, fallback }.");
            return null;
        }

        reader.UnknownKeys(item, RequestKeys, "a request", path + ".");
        var name = item.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : null;
        if (name is null)
        {
            reader.Error(path + ".name", "'name' is required: the name its response has in later requests and the shape.");
        }
        else if (!reader.NewName(name, path + ".name", scope))
        {
            name = null;
        }

        var request = ReadCall(reader, item, path, name, scope, origin, errors);
        FetchRequest? fallback = null;
        if (item.TryGetProperty("fallback", out var f) && f.ValueKind != JsonValueKind.Null)
        {
            if (f.ValueKind != JsonValueKind.Object)
            {
                reader.Error(path + ".fallback", "'fallback' is a request without a name: { path, params, headers, not_found, base }.");
            }
            else
            {
                reader.UnknownKeys(f, FallbackKeys, "a fallback", path + ".fallback.");
                fallback = ReadCall(reader, f, path + ".fallback", name, scope, origin, errors);
                if (request is { NotFound.Count: 0 })
                {
                    reader.Error(path + ".not_found", "A request with a 'fallback' lists the 'not_found' statuses that send it.");
                }
            }
        }

        if (name is not null)
        {
            scope.Add(name); // Later requests and the shape read this response.
        }

        // A fallback without its own base goes where the request it replaces goes.
        return request is null ? null : request with { Fallback = fallback is null ? null : fallback with { Base = fallback.Base ?? request.Base } };
    }

    /// <summary>A request's call: its path and params, headers, "not found" statuses and own base.</summary>
    private static FetchRequest? ReadCall(
        DefinitionReader reader, JsonElement item, string path, string? name, ScopeNames scope, RuleOrigin origin, List<RuleDiagnostic> errors)
    {
        FetchBase? ownBase = null;
        if (item.TryGetProperty("base", out var b) && b.ValueKind != JsonValueKind.Null)
        {
            ownBase = ReadBase(reader, item, path + ".base", origin, errors);
        }

        var template = item.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : null;
        var placeholders = PathPlaceholders(reader, template, path + ".path");
        var parameters = new List<RuleLet>();
        var declared = new HashSet<string>(StringComparer.Ordinal);
        if (item.TryGetProperty("params", out var ps) && ps.ValueKind != JsonValueKind.Null)
        {
            foreach (var (param, value, at) in reader.Entries(ps, path + ".params", "formula") ?? [])
            {
                declared.Add(param);
                if (!placeholders.Contains(param, StringComparer.Ordinal))
                {
                    reader.Error(at, $"The path has no placeholder {{{param}}}.");
                }
                else if (reader.Formula(value, at, scope.Names) is { } formula)
                {
                    parameters.Add(new RuleLet(param, formula));
                }
            }
        }

        foreach (var missing in placeholders.Where(x => !declared.Contains(x)))
        {
            reader.Error(path + ".params", $"The placeholder {{{missing}}} needs a param.");
        }

        var headers = ReadHeaders(reader, item, path + ".headers");
        var notFound = ReadStatuses(reader, item, path + ".not_found");
        return name is null || template is null ? null : new FetchRequest(name, template, parameters, headers, notFound) { Base = ownBase };
    }

    private static List<string> PathPlaceholders(DefinitionReader reader, string? template, string path)
    {
        if (template is null || !template.StartsWith('/'))
        {
            reader.Error(path, "'path' is required: it starts with '/' and is added to the base.");
            return [];
        }

        // The base is fixed or a secret, so the path is checked on its own (no fragment, balanced placeholders).
        var (url, problem) = HttpToolRules.ParseUrl("https://base.invalid" + template);
        if (url is null)
        {
            reader.Error(path, problem!);
            return [];
        }

        return [.. url.Placeholders];
    }

    private static List<FetchHeader> ReadHeaders(DefinitionReader reader, JsonElement item, string path)
    {
        var headers = new List<FetchHeader>();
        if (!item.TryGetProperty("headers", out var h) || h.ValueKind == JsonValueKind.Null)
        {
            return headers;
        }

        if (h.ValueKind != JsonValueKind.Object || h.EnumerateObject().Count() > MaxRequestHeaders)
        {
            reader.Error(path, $"'headers' is a mapping of at most {MaxRequestHeaders} header names to fixed text or secret(\"NAME\").");
            return headers;
        }

        foreach (var header in h.EnumerateObject())
        {
            var at = $"{path}.{header.Name}";
            var value = header.Value.ValueKind == JsonValueKind.String ? header.Value.GetString()! : null;
            var secret = SecretOf(value);
            if (HttpToolRules.HeaderNameProblem(header.Name) is { } problem)
            {
                reader.Error(at, problem);
            }
            else if (headers.Any(other => string.Equals(other.Name, header.Name, StringComparison.OrdinalIgnoreCase)))
            {
                reader.Error(at, $"The header '{header.Name}' is named twice: header names are unique ignoring case.");
            }
            else if (value is null || value.Length > HttpToolRules.MaxHeaderValueLength || value.Any(char.IsControl)
                || (secret is null && value.StartsWith("secret(", StringComparison.Ordinal)))
            {
                reader.Error(at, $"A header value is fixed text of at most {HttpToolRules.MaxHeaderValueLength} characters, or secret(\"NAME\").");
            }
            else if (secret is null && HttpToolRules.IsCredentialHeader(header.Name))
            {
                reader.Error(at, $"The header '{header.Name}' is a credential: take its value from a pack secret, secret(\"NAME\").");
            }
            else
            {
                headers.Add(new FetchHeader(header.Name, secret is null ? value : null, secret));
            }
        }

        return headers;
    }

    private static List<int> ReadStatuses(DefinitionReader reader, JsonElement item, string path)
    {
        var statuses = new List<int>();
        if (!item.TryGetProperty("not_found", out var nf) || nf.ValueKind == JsonValueKind.Null)
        {
            return statuses;
        }

        if (nf.ValueKind != JsonValueKind.Array
            || nf.EnumerateArray().Any(s => !s.TryGetInt32(out var status) || status is < 400 or > 599))
        {
            reader.Error(path, "'not_found' is a list of HTTP statuses from 400 to 599.");
            return statuses;
        }

        statuses.AddRange(nf.EnumerateArray().Select(s => s.GetInt32()).Distinct());
        return statuses;
    }

    private static FetchErrorCodes? ReadErrorCodes(DefinitionReader reader, JsonElement codes)
    {
        if (codes.ValueKind != JsonValueKind.Object)
        {
            reader.Error("error_codes", "'error_codes' is a mapping: { not_found, unavailable }.");
            return null;
        }

        reader.UnknownKeys(codes, ["not_found", "unavailable"], "'error_codes'", "error_codes.");
        string? Code(string name)
        {
            if (!codes.TryGetProperty(name, out var c) || c.ValueKind == JsonValueKind.Null)
            {
                return null;
            }

            if (c.ValueKind == JsonValueKind.String && ErrorCode().IsMatch(c.GetString()!))
            {
                return c.GetString();
            }

            reader.Error("error_codes." + name, "An error code is upper-case letters, digits and '_' (MARKET_DATA_NOT_FOUND).");
            return null;
        }

        return new FetchErrorCodes(Code("not_found"), Code("unavailable"));
    }

    private static T? UserField<T>(List<RuleDiagnostic> errors, string path, string message)
        where T : class
    {
        errors.Add(new RuleDiagnostic(DefinitionErrorCodes.UserPackField, path, message));
        return null;
    }

    [GeneratedRegex("""^secret\("(?<name>[A-Za-z_][A-Za-z0-9_]{0,63})"\)$""", RegexOptions.CultureInvariant)]
    private static partial Regex SecretCall();

    [GeneratedRegex("^[A-Z][A-Z0-9_]{2,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex ErrorCode();
}
