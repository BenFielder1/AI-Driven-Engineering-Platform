using Microsoft.AspNetCore.Http.HttpResults;
using Tevrin.Api.Auth;
using Tevrin.Api.Errors;
using Tevrin.Domain.Access;
using Tevrin.Domain.Common;
using Tevrin.Platform.Accounts;

namespace Tevrin.Api.Features.Auth;

/// <summary>FR-483: <c>POST /api/auth/verify-email/confirm</c>: the token from the verification email's link.</summary>
public sealed record ConfirmEmailVerificationRequest(string? Token);

/// <summary>
/// FR-483 (1.0.0, M101), §6: verifying an account's email by link. The signed-in account asks for a link (sent by a
/// background job when SMTP is configured); the link's page posts its token here, anonymously. The work is
/// <see cref="EmailVerification"/> (Tevrin.Platform); an admin marks an email verified from the admin users routes.
/// </summary>
public static class EmailVerificationEndpoints
{
    public static IEndpointRouteBuilder MapEmailVerificationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/auth/verify-email").WithTags("Auth");

        group.MapPost("", RequestAsync)
            .WithName("RequestEmailVerification")
            .WithSummary("FR-483: email a verification link (valid 24 hours, single use) to the signed-in account's address. 202 when queued; 409 CONFLICT when the email is already verified or SMTP isn't configured (GET /api/auth/providers says which: emailVerification); 429 RATE_LIMITED per minute and past the daily cap (Auth:EmailVerification:MaxPerDay, default 5). The link's token is in its fragment (/verify-email#token=…).")
            .RequireAuthorization()
            .RequireRateLimiting(AuthConstants.VerifyEmailRateLimit)
            .Produces(StatusCodes.Status202Accepted)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPost("/confirm", ConfirmAsync)
            .WithName("ConfirmEmailVerification")
            .WithSummary("FR-483: confirm a verification link's token (anonymous: the token is the credential); the account's email becomes verified. 404 NOT_FOUND for an unknown token; 410 LINK_USED once used; 410 LINK_EXPIRED after 24 hours or when the account's email changed. Rate limited per IP.")
            .AllowAnonymous()
            .SkipAntiforgery()
            .RequireRateLimiting(AuthConstants.VerifyEmailConfirmRateLimit)
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status410Gone)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return app;
    }

    private static async Task<Results<Accepted, ProblemHttpResult>> RequestAsync(
        ICurrentUser currentUser, EmailVerification verification, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return ApiProblems.Of(ErrorCodes.Unauthenticated, "Sign in to continue.");
        }

        var result = await verification.RequestAsync(userId, cancellationToken);
        return result.IsSuccess ? TypedResults.Accepted((string?)null) : ApiProblems.FromError(result.Error!);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> ConfirmAsync(
        ConfirmEmailVerificationRequest request, EmailVerification verification, CancellationToken cancellationToken)
    {
        var result = await verification.ConfirmAsync(request.Token, cancellationToken);
        if (result.IsSuccess)
        {
            return TypedResults.NoContent();
        }

        // §6: both link refusals are 410 here (the approval links keep LINK_USED → 409).
        var error = result.Error!;
        return error.Code is ErrorCodes.LinkUsed or ErrorCodes.LinkExpired
            ? ApiProblems.FromError(error, StatusCodes.Status410Gone)
            : ApiProblems.FromError(error);
    }
}
