using System.Buffers.Text;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Engine.Domain.Common;

namespace Tevrin.Domain.Apps;

/// <summary>The checked and normalised fields of an app (names and text trimmed, blank optional fields <c>null</c>).</summary>
public sealed record DeveloperAppFields(string Name, string? Description, string? WebsiteUrl);

/// <summary>
/// FR-472, FR-473 (1.0.0): the pure rules of developer apps: the fields, the 20-app limit, the client id and secret
/// formats, and who may get a token. SPEC §9.2 puts these in <c>Tevrin.Platform.Domain</c>, which doesn't exist yet; until
/// it does they live here (PROGRESS M100 decision), next to <see cref="Access.ApiTokenRules"/>.
/// </summary>
public static class DeveloperAppRules
{
    /// <summary>FR-472: a user has at most 20 apps.</summary>
    public const int MaxAppsPerUser = 20;

    public const int MaxNameLength = 100;

    public const int MaxDescriptionLength = 1000;

    public const int MaxWebsiteUrlLength = 2000;

    /// <summary>The limit <c>LIMIT_EXCEEDED</c> names in <c>reason</c> when a user has 20 apps.</summary>
    public const string AppsLimit = "apps";

    /// <summary>A client id is <c>app_</c> + 32 lowercase hex characters (16 random bytes).</summary>
    public const string ClientIdPrefix = "app_";

    public const int ClientIdBytes = 16;

    /// <summary>A client secret is <c>tevrin_cs_</c> + base64url(32 random bytes), shown once (FR-473). The prefix lets
    /// secret scanners find a leaked one.</summary>
    public const string ClientSecretPrefix = "tevrin_cs_";

    public const int ClientSecretBytes = 32;

    /// <summary>FR-476: <c>last_used_at</c> is written at most this often per app (each write moves <c>xmin</c>).</summary>
    public static readonly TimeSpan LastUsedResolution = TimeSpan.FromMinutes(5);

    /// <summary>Builds a client id from <see cref="ClientIdBytes"/> random bytes (randomness is the caller's seam).</summary>
    public static string FormatClientId(ReadOnlySpan<byte> random)
    {
        if (random.Length != ClientIdBytes)
        {
            throw new ArgumentException($"A client id is made of {ClientIdBytes} bytes.", nameof(random));
        }

        return ClientIdPrefix + Convert.ToHexStringLower(random);
    }

    /// <summary>Builds a client secret from <see cref="ClientSecretBytes"/> random bytes.</summary>
    public static string FormatClientSecret(ReadOnlySpan<byte> random)
    {
        if (random.Length != ClientSecretBytes)
        {
            throw new ArgumentException($"A client secret is made of {ClientSecretBytes} bytes.", nameof(random));
        }

        return ClientSecretPrefix + Base64Url.EncodeToString(random);
    }

    /// <summary>
    /// FR-472: a name (required, at most 100 characters), a description (at most 1,000) and a website (an absolute
    /// <c>http</c> or <c>https</c> URL of at most 2,000 characters). Blank optional fields become <c>null</c>. Every
    /// problem is reported at once as <c>VALIDATION</c>, each detail <c>"field: message"</c>.
    /// </summary>
    public static Result<DeveloperAppFields> Validate(string? name, string? description, string? websiteUrl)
    {
        var problems = new List<string>();
        var trimmedName = name?.Trim() ?? string.Empty;
        if (trimmedName.Length == 0)
        {
            problems.Add("name: An app name is required.");
        }
        else if (trimmedName.Length > MaxNameLength)
        {
            problems.Add($"name: An app name is at most {MaxNameLength} characters.");
        }

        var trimmedDescription = Blank(description);
        if (trimmedDescription is { Length: > MaxDescriptionLength })
        {
            problems.Add($"description: A description is at most {MaxDescriptionLength} characters.");
        }

        var trimmedWebsite = Blank(websiteUrl);
        if (trimmedWebsite is not null && !IsWebsiteUrl(trimmedWebsite))
        {
            problems.Add($"websiteUrl: The website must be an absolute http or https URL of at most {MaxWebsiteUrlLength} characters.");
        }

        return problems.Count == 0
            ? Result.Success(new DeveloperAppFields(trimmedName, trimmedDescription, trimmedWebsite))
            : Result.Failure<DeveloperAppFields>(new DomainError(ErrorCodes.Validation, "The app is invalid.") { Details = problems });
    }

    /// <summary>An absolute <c>http</c> or <c>https</c> URL of at most <see cref="MaxWebsiteUrlLength"/> characters.</summary>
    public static bool IsWebsiteUrl(string? value) =>
        value is { Length: > 0 and <= MaxWebsiteUrlLength }
        && Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && !string.IsNullOrEmpty(uri.Host);

    /// <summary>FR-472: <c>null</c> when a user holding <paramref name="currentCount"/> apps may create one more, else 409
    /// <c>LIMIT_EXCEEDED</c> naming the <see cref="AppsLimit"/> limit.</summary>
    public static DomainError? CheckAdd(int currentCount) =>
        currentCount < MaxAppsPerUser
            ? null
            : new DomainError(ErrorCodes.LimitExceeded, $"You can have at most {MaxAppsPerUser} apps.") { Reason = AppsLimit };

    /// <summary>FR-472: 409 <c>CONFLICT</c> when the owner already has an app with this name.</summary>
    public static DomainError NameTaken() =>
        new(ErrorCodes.Conflict, "You already have an app with this name.") { Field = "name" };

    /// <summary>FR-473, §4.110: a disabled app gets <c>invalid_client</c> at the token endpoint. A client with no app row
    /// (not created through FR-472 or FR-474) is OpenIddict's alone to judge.</summary>
    public static bool IsRefusedAtTokenEndpoint(DeveloperAppStatus? status) => status == DeveloperAppStatus.Disabled;

    /// <summary>FR-476: whether a token issued at <paramref name="now"/> should be written to <c>last_used_at</c>.</summary>
    public static bool ShouldRecordUse(DateTimeOffset? lastUsedAt, DateTimeOffset now) =>
        lastUsedAt is null || now - lastUsedAt.Value >= LastUsedResolution;

    private static string? Blank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
