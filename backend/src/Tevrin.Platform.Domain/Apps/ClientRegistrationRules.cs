using System.Text.Json;

namespace Tevrin.Platform.Domain.Apps;

/// <summary>The accepted metadata of an RFC 7591 registration (FR-474).</summary>
public sealed record ClientRegistrationMetadata(string ClientName, string? ClientUri, string TokenEndpointAuthMethod);

/// <summary>A registration body checked against the FR-474 profile: the metadata, or the <c>error_description</c> of a
/// 400 <c>invalid_client_metadata</c>.</summary>
public sealed record ClientRegistrationCheck(ClientRegistrationMetadata? Metadata, string? Problem)
{
    public bool IsValid => Metadata is not null;
}

/// <summary>
/// FR-474 (1.0.0), RFC 7591: the one registration profile Tevrin accepts. <c>grant_types</c> is exactly
/// <c>["client_credentials"]</c> (RFC 7591 §2: omitted means <c>authorization_code</c>, which isn't offered);
/// <c>token_endpoint_auth_method</c> is <c>client_secret_basic</c> (the default) or <c>client_secret_post</c>;
/// <c>client_name</c> is required (it becomes the app's name, FR-472); <c>client_uri</c> is optional (the website). Any
/// other member (<c>redirect_uris</c>, <c>response_types</c>, <c>scope</c>, …) is refused, so nothing is silently dropped.
/// </summary>
public static class ClientRegistrationRules
{
    public const string ClientCredentials = "client_credentials";
    public const string ClientSecretBasic = "client_secret_basic";
    public const string ClientSecretPost = "client_secret_post";

    public const string ClientName = "client_name";
    public const string ClientUri = "client_uri";
    public const string GrantTypes = "grant_types";
    public const string TokenEndpointAuthMethod = "token_endpoint_auth_method";

    private static readonly HashSet<string> Allowed = new(StringComparer.Ordinal) { ClientName, ClientUri, GrantTypes, TokenEndpointAuthMethod };

    /// <summary>Checks a parsed registration body; every problem is named in the description.</summary>
    public static ClientRegistrationCheck Check(JsonElement body)
    {
        if (body.ValueKind != JsonValueKind.Object)
        {
            return Refuse("The request body must be a JSON object.");
        }

        var problems = new List<string>();
        foreach (var member in body.EnumerateObject().Where(m => !Allowed.Contains(m.Name)).Select(m => m.Name).Distinct(StringComparer.Ordinal))
        {
            problems.Add($"{member} is not supported: only client_credentials clients are registered.");
        }

        var name = body.TryGetProperty(ClientName, out var nameElement) && nameElement.ValueKind == JsonValueKind.String
            ? nameElement.GetString()
            : null;
        if (string.IsNullOrWhiteSpace(name))
        {
            problems.Add("client_name is required.");
        }
        else if (name.Trim().Length > DeveloperAppRules.MaxNameLength)
        {
            problems.Add($"client_name is at most {DeveloperAppRules.MaxNameLength} characters.");
        }

        string? uri = null;
        if (body.TryGetProperty(ClientUri, out var uriElement) && uriElement.ValueKind != JsonValueKind.Null)
        {
            uri = uriElement.ValueKind == JsonValueKind.String ? uriElement.GetString()?.Trim() : null;
            if (!DeveloperAppRules.IsWebsiteUrl(uri))
            {
                problems.Add("client_uri must be an absolute http or https URL.");
            }
        }

        if (!IsClientCredentialsOnly(body))
        {
            problems.Add("grant_types must be [\"client_credentials\"].");
        }

        var method = ClientSecretBasic;
        if (body.TryGetProperty(TokenEndpointAuthMethod, out var methodElement))
        {
            method = methodElement.ValueKind == JsonValueKind.String ? methodElement.GetString() ?? string.Empty : string.Empty;
            if (method is not (ClientSecretBasic or ClientSecretPost))
            {
                problems.Add("token_endpoint_auth_method must be client_secret_basic or client_secret_post.");
            }
        }

        return problems.Count > 0
            ? Refuse(string.Join(" ", problems))
            : new ClientRegistrationCheck(new ClientRegistrationMetadata(name!.Trim(), string.IsNullOrEmpty(uri) ? null : uri, method), null);
    }

    private static bool IsClientCredentialsOnly(JsonElement body) =>
        body.TryGetProperty(GrantTypes, out var grants)
        && grants.ValueKind == JsonValueKind.Array
        && grants.GetArrayLength() == 1
        && grants[0].ValueKind == JsonValueKind.String
        && grants[0].GetString() == ClientCredentials;

    private static ClientRegistrationCheck Refuse(string problem) => new(null, problem);
}
