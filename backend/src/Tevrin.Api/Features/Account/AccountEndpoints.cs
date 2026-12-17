using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Net.Http.Headers;
using Npgsql;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Api.Features.Auth;
using Tevrin.Domain.Access;
using Tevrin.Domain.Accounts;
using Tevrin.Domain.Common;
using Tevrin.Domain.Entities;
using Tevrin.Infrastructure.Accounts;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Features.Account;

/// <summary>
/// FR-590 (1.1.0): the signed-in user's preferences (defaults when none were saved). <c>updatedAt</c> is when they were
/// last saved, or <see langword="null"/> when the user never saved any, so a client can tell "never saved" (keep a
/// choice made in this browser) from "saved as the default".
/// </summary>
public sealed record UserPreferencesDto(ThemePreference Theme, TimelineVerbosity TimelineVerbosity, string? TimeZone, DateTimeOffset? UpdatedAt);

/// <summary>FR-590: <c>PUT /api/me/preferences</c> replaces all three. <c>theme</c> and <c>timelineVerbosity</c> are
/// required; <c>timeZone</c> is an IANA id, and null or empty clears it.</summary>
public sealed record UpdateUserPreferencesRequest
{
    public ThemePreference? Theme { get; init; }

    public TimelineVerbosity? TimelineVerbosity { get; init; }

    [MaxLength(UserPreferenceRules.MaxTimeZoneLength)]
    public string? TimeZone { get; init; }
}

/// <summary>FR-589: the body of <c>PUT /api/me/avatar</c> (multipart/form-data), one part named <c>file</c>. It
/// describes the contract only: the endpoint reads the form itself.</summary>
public sealed record AvatarUploadForm
{
    /// <summary>The picture: JPEG, PNG or WebP, up to 2 MB.</summary>
    public IFormFile File { get; init; } = null!;
}

/// <summary>FR-589: the avatar upload's accepts metadata. Routing reads it and takes any content type, so a body that
/// isn't a multipart form reaches the handler (400 AVATAR_INVALID, reason empty) instead of the framework's 415; the
/// contract documents only <c>multipart/form-data</c> (<see cref="AccountEndpoints.AnyContentType"/> is removed there).</summary>
internal sealed class AvatarUploadAccepts : Microsoft.AspNetCore.Http.Metadata.IAcceptsMetadata
{
    public IReadOnlyList<string> ContentTypes { get; } = [AccountEndpoints.MultipartFormData, AccountEndpoints.AnyContentType];

    public Type? RequestType => typeof(AvatarUploadForm);

    public bool IsOptional => false;
}

/// <summary>
/// FR-589, FR-590 (1.1.0), §6: the account settings the web app's Settings → Profile and Appearance pages use, beside
/// <c>PATCH /api/auth/me</c> (name, commit credit). <c>/api/me/avatar</c> and <c>/api/me/preferences</c> need a browser
/// session; <c>/api/avatars/{hash}</c> serves a stored picture to anyone signed in.
/// </summary>
public static class AccountEndpoints
{
    /// <summary>The largest upload request: the 2 MB picture plus the multipart framing. A larger body is refused
    /// before it is read.</summary>
    public const long MaxAvatarRequestBytes = AvatarRules.MaxBytes + (64 * 1024);

    /// <summary>A picture's address is its content hash, so it never changes: cached for a year, only by the browser.</summary>
    public const string AvatarCacheControl = "private, max-age=31536000, immutable";

    /// <summary>The multipart part that holds the picture.</summary>
    public const string AvatarFilePart = "file";

    internal const string MultipartFormData = "multipart/form-data";

    internal const string AnyContentType = "*/*";

    public static IEndpointRouteBuilder MapAccountEndpoints(this IEndpointRouteBuilder app)
    {
        var me = app.MapGroup("/api/me")
            .WithTags("Account")
            .RequireAuthorization(AuthConstants.BrowserSessionPolicy)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        me.MapPut("/avatar", UploadAvatarAsync)
            .WithName("UploadMyAvatar")
            .WithSummary("FR-589: upload a profile picture (multipart/form-data, one part named file): JPEG, PNG or WebP by its bytes, up to 2 MB and 4096 × 4096 px, one frame. " +
                "It is turned by its EXIF orientation, cropped to a centred square and stored as a 256 × 256 WebP without metadata; the answer is the user with avatarUrl /api/avatars/{hash}. " +
                "Anything else is 400 AVATAR_INVALID (reason: empty when no file part was sent, too_large, unsupported_type, animated, too_many_pixels or unreadable) and nothing is stored. " +
                "At most 10 uploads per 10 minutes per user (429 RATE_LIMITED). Browser session only.")
            // The cookie session's antiforgery header is checked by the Tevrin antiforgery middleware like any other write.
            .DisableAntiforgery()
            .RequireRateLimiting(AuthConstants.AvatarUploadRateLimit)
            .WithMetadata(new RequestSizeLimitAttribute(MaxAvatarRequestBytes))
            .WithFormOptions(multipartBodyLengthLimit: MaxAvatarRequestBytes)
            .WithMetadata(new AvatarUploadAccepts())
            .AddOpenApiOperationTransformer((operation, _, _) =>
            {
                operation.RequestBody?.Content?.Remove(AnyContentType);
                return Task.CompletedTask;
            })
            .Produces<UserDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        me.MapDelete("/avatar", DeleteAvatarAsync)
            .WithName("DeleteMyAvatar")
            .WithSummary("FR-589: remove the uploaded profile picture (repeating it changes nothing). The answer is the user, with avatarUrl null (the UI shows initials). Browser session only.")
            .Produces<UserDto>();

        me.MapGet("/preferences", GetPreferencesAsync)
            .WithName("GetMyPreferences")
            .WithSummary("FR-590: the signed-in user's theme (light, dark, system), timeline verbosity (summary, detailed) and time zone (IANA id or null); defaults system, detailed, null. Browser session only.")
            .Produces<UserPreferencesDto>();

        me.MapPut("/preferences", UpdatePreferencesAsync)
            .WithName("UpdateMyPreferences")
            .WithSummary("FR-590: replace the signed-in user's preferences, so they follow the user between browsers. theme and timelineVerbosity are required; timeZone is an IANA id (null or empty clears it). 400 VALIDATION otherwise. Browser session only.")
            .Produces<UserPreferencesDto>()
            .ProducesValidationProblem();

        app.MapGet("/api/avatars/{hash}", GetAvatarAsync)
            .WithTags("Account")
            .WithName("GetAvatar")
            .WithSummary("FR-589: a stored profile picture by its content hash (64 lowercase hex): image/webp with X-Content-Type-Options: nosniff and Cache-Control: private, max-age=31536000, immutable. 404 NOT_FOUND for any other hash. Signed in.")
            .RequireAuthorization()
            .Produces<byte[]>(StatusCodes.Status200OK, AvatarRules.ContentType)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return app;
    }

    private static async Task<Results<Ok<UserDto>, ProblemHttpResult>> UploadAvatarAsync(
        HttpRequest request,
        ICurrentUser currentUser,
        TevrinDbContext db,
        IAvatarImageProcessor images,
        IAvatarStore avatars,
        CancellationToken cancellationToken)
    {
        // The form is read here, not bound, so a request that isn't multipart (or has no file part) is AVATAR_INVALID
        // like any other bad upload, not the framework's 415. The part's name and Content-Type are ignored: the bytes
        // decide (AvatarRules.Sniff).
        var (upload, rejection) = await ReadUploadAsync(request, cancellationToken);
        if (rejection is { } refused)
        {
            return ApiProblems.FromError(AvatarRules.Error(refused));
        }

        var processed = await images.ProcessAsync(upload, cancellationToken);
        if (processed.IsFailure)
        {
            return ApiProblems.FromError(processed.Error!);
        }

        var userId = currentUser.RequiredUserId;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return ApiProblems.Of(ErrorCodes.Unauthenticated, "Sign in to continue.");
        }

        var stored = new StoredAvatar(processed.Value, AvatarRules.ContentHash(processed.Value));
        await avatars.SaveAsync(userId, stored, cancellationToken);
        return TypedResults.Ok(UserDto.From(user, stored.ContentHash));
    }

    private static async Task<Results<Ok<UserDto>, ProblemHttpResult>> DeleteAvatarAsync(
        ICurrentUser currentUser, TevrinDbContext db, IAvatarStore avatars, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var user = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
        if (user is null)
        {
            return ApiProblems.Of(ErrorCodes.Unauthenticated, "Sign in to continue.");
        }

        await avatars.DeleteAsync(userId, cancellationToken);
        return TypedResults.Ok(UserDto.From(user));
    }

    private static async Task<Results<FileContentHttpResult, ProblemHttpResult>> GetAvatarAsync(
        string hash, HttpContext http, IAvatarStore avatars, CancellationToken cancellationToken)
    {
        var avatar = AvatarRules.IsContentHash(hash) ? await avatars.FindByHashAsync(hash, cancellationToken) : null;
        if (avatar is null)
        {
            return ApiProblems.NotFound("The picture was not found.");
        }

        http.Response.Headers[HeaderNames.XContentTypeOptions] = "nosniff";
        http.Response.Headers[HeaderNames.CacheControl] = AvatarCacheControl;
        return TypedResults.File(avatar.Content, AvatarRules.ContentType, entityTag: new EntityTagHeaderValue($"\"{avatar.ContentHash}\""));
    }

    private static async Task<Ok<UserPreferencesDto>> GetPreferencesAsync(
        ICurrentUser currentUser, TevrinDbContext db, CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var saved = await db.UserPreferences.AsNoTracking().FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        return TypedResults.Ok(saved is null ? ToDto(UserPreferenceRules.Defaults, null) : ToDto(saved));
    }

    private static async Task<Results<Ok<UserPreferencesDto>, ValidationProblem>> UpdatePreferencesAsync(
        UpdateUserPreferencesRequest request,
        ICurrentUser currentUser,
        TevrinDbContext db,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var values = UserPreferenceRules.Check(request.Theme, request.TimelineVerbosity, request.TimeZone);
        if (values.IsFailure)
        {
            return ApiProblems.Validation(values.Error!);
        }

        var userId = currentUser.RequiredUserId;
        var clock = time.GetUtcNow();
        var now = clock.AddTicks(-(clock.Ticks % 10)); // timestamptz keeps microseconds: answer what a GET will read
        try
        {
            await SaveAsync(db, userId, values.Value, now, cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A concurrent first save of the same user's preferences: last writer wins.
            db.ChangeTracker.Clear();
            await SaveAsync(db, userId, values.Value, now, cancellationToken);
        }

        return TypedResults.Ok(ToDto(values.Value, now));
    }

    private static async Task SaveAsync(TevrinDbContext db, Guid userId, UserPreferenceValues values, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var saved = await db.UserPreferences.FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);
        if (saved is null)
        {
            saved = new UserPreferences { UserId = userId };
            db.UserPreferences.Add(saved);
        }

        saved.Theme = values.Theme;
        saved.TimelineVerbosity = values.TimelineVerbosity;
        saved.TimeZone = values.TimeZone;
        saved.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken);
    }

    private static UserPreferencesDto ToDto(UserPreferenceValues values, DateTimeOffset? updatedAt) =>
        new(values.Theme, values.TimelineVerbosity, values.TimeZone, updatedAt);

    private static UserPreferencesDto ToDto(UserPreferences saved) => new(saved.Theme, saved.TimelineVerbosity, saved.TimeZone, saved.UpdatedAt);

    /// <summary>The <c>file</c> part's bytes (at most one more than the limit, so the rules see it is too large), or
    /// why there is none.</summary>
    private static async Task<(byte[] Upload, AvatarRejection? Rejection)> ReadUploadAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (!request.HasFormContentType)
        {
            return ([], AvatarRejection.Empty);
        }

        IFormCollection form;
        try
        {
            form = await request.ReadFormAsync(cancellationToken);
        }
        catch (InvalidDataException)
        {
            // Over the multipart limit, or not well-formed multipart.
            return ([], request.ContentLength > MaxAvatarRequestBytes ? AvatarRejection.TooLarge : AvatarRejection.Unreadable);
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            return ([], AvatarRejection.TooLarge);
        }

        return form.Files.GetFile(AvatarFilePart) is { } file
            ? (await ReadCappedAsync(file, AvatarRules.MaxBytes + 1, cancellationToken), null)
            : ([], AvatarRejection.Empty);
    }

    private static async Task<byte[]> ReadCappedAsync(IFormFile file, int max, CancellationToken cancellationToken)
    {
        await using var stream = file.OpenReadStream();
        using var collected = new MemoryStream();
        var buffer = new byte[81_920];
        int read;
        while (collected.Length < max && (read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, max - collected.Length)), cancellationToken)) > 0)
        {
            collected.Write(buffer, 0, read);
        }

        return collected.ToArray();
    }
}
