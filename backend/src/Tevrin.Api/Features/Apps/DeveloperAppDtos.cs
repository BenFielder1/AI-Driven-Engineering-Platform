using System.ComponentModel.DataAnnotations;
using Tevrin.Domain.Entities;
using Tevrin.Platform.Domain.Apps;

namespace Tevrin.Api.Features.Apps;

/// <summary>
/// FR-472, FR-476: a developer app as listed. Never carries the client secret. <c>workflowCount</c> counts the app's
/// active access grants (FR-486, M102; 0 until then). <c>lastUsedAt</c> is when it last got a token (5-minute
/// resolution). <c>version</c> is the concurrency token to send with a PATCH.
/// </summary>
public sealed record DeveloperAppDto(
    Guid Id,
    string Name,
    string? Description,
    string? WebsiteUrl,
    string ClientId,
    DeveloperAppStatus Status,
    int WorkflowCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt,
    int Version);

/// <summary>§9.5: where an app gets tokens and calls workflows (<c>App:AuthBaseUrl</c>, <c>App:ConsumerBaseUrl</c>),
/// for the snippets on the app page (FR-476). <c>consumerApiBaseUrl</c> has no trailing slash; routes start at <c>/v1</c>.</summary>
public sealed record DeveloperAppEndpointsDto(string TokenEndpoint, string RegistrationEndpoint, string ConsumerApiBaseUrl);

/// <summary>FR-472, FR-476: one app with the endpoints its snippets use. Never carries the client secret.</summary>
public sealed record DeveloperAppDetailDto(
    Guid Id,
    string Name,
    string? Description,
    string? WebsiteUrl,
    string ClientId,
    DeveloperAppStatus Status,
    int WorkflowCount,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt,
    int Version,
    DeveloperAppEndpointsDto Endpoints);

/// <summary>FR-472: a new app. <see cref="ClientSecret"/> is shown once and can't be retrieved again.</summary>
public sealed record CreatedDeveloperAppDto(DeveloperAppDetailDto App, string ClientSecret);

/// <summary>FR-473: a replaced client secret, shown once. The old one stopped working.</summary>
public sealed record DeveloperAppSecretDto(string ClientId, string ClientSecret);

/// <summary>FR-475: a new initial access token, shown once, valid for one registration until <see cref="ExpiresAt"/>
/// (1 hour), with the endpoint to present it to.</summary>
public sealed record CreatedInitialAccessTokenDto(Guid Id, string Token, DateTimeOffset ExpiresAt, string RegistrationEndpoint);

/// <summary>FR-472: create an app.</summary>
public sealed record CreateDeveloperAppRequest
{
    [Required]
    [MaxLength(DeveloperAppRules.MaxNameLength)]
    public string Name { get; init; } = string.Empty;

    [MaxLength(DeveloperAppRules.MaxDescriptionLength)]
    public string? Description { get; init; }

    /// <summary>An absolute http or https URL.</summary>
    [MaxLength(DeveloperAppRules.MaxWebsiteUrlLength)]
    public string? WebsiteUrl { get; init; }
}

/// <summary>FR-472: change an app's details. An omitted (<c>null</c>) field is unchanged; an empty description or website
/// clears it. Send the <c>version</c> you read (409 <c>CONFLICT</c> when it is stale).</summary>
public sealed record UpdateDeveloperAppRequest
{
    [MaxLength(DeveloperAppRules.MaxNameLength)]
    public string? Name { get; init; }

    [MaxLength(DeveloperAppRules.MaxDescriptionLength)]
    public string? Description { get; init; }

    [MaxLength(DeveloperAppRules.MaxWebsiteUrlLength)]
    public string? WebsiteUrl { get; init; }

    public int Version { get; init; }
}

/// <summary>§9.5 (section <c>App</c>): the public base URLs of the auth host (<c>App__AuthBaseUrl</c>) and the consumer
/// API (<c>App__ConsumerBaseUrl</c>), siblings of <c>App__PublicBaseUrl</c>, which the UI shows in snippets.</summary>
public sealed class DeveloperAppUrlOptions
{
    public const string SectionName = "App";

    /// <summary>The auth host's endpoints live under <c>/connect</c> (FR-468); the API maps none of them (FR-502).</summary>
    private const string ConnectSegment = "connect";

    public string AuthBaseUrl { get; set; } = "http://localhost:8081";

    public string ConsumerBaseUrl { get; set; } = "http://localhost:8082";

    public DeveloperAppEndpointsDto Endpoints() => new(
        Join(AuthBaseUrl, $"{ConnectSegment}/token"),
        Join(AuthBaseUrl, $"{ConnectSegment}/register"),
        ConsumerBaseUrl.TrimEnd('/'));

    /// <summary>An absolute http or https URL.</summary>
    public static bool IsBaseUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    private static string Join(string baseUrl, string path) => baseUrl.TrimEnd('/') + "/" + path;
}
