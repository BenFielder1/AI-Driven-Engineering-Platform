using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Identity;
using Tevrin.Api.Errors;
using Tevrin.Api.Features.Auth;
using Tevrin.Infrastructure.Accounts;
using Tevrin.Infrastructure.Persistence.Identity;
using Tevrin.Platform.Accounts;

namespace Tevrin.Api.Auth;

/// <summary>Whether the testing seam is mapped (FR-539, D-1.0.0-76).</summary>
public enum TestingSeamDecision
{
    NotMapped,
    Mapped,

    /// <summary>The E2E mode is on outside Development and Testing: the API refuses to start.</summary>
    Refused,
}

/// <summary>
/// FR-538, FR-539, D-1.0.0-76 (1.0.0, M109): <c>POST /api/testing/sign-in</c>, the test-only seam integration and E2E tests
/// sign in through now that the password endpoints are gone. It is mapped when the environment is <c>Testing</c>, or when
/// the E2E mode (<c>Testing:SignInSeam=true</c>) is on in Development; turning the E2E mode on anywhere else stops the API.
/// It is never mapped while the build writes <c>api.json</c>, and is excluded from the contract either way.
/// </summary>
public static partial class TestingSignIn
{
    public const string Route = "/api/testing/sign-in";

    /// <summary>The E2E mode's switch (env <c>Testing__SignInSeam</c>).</summary>
    public const string E2EModeKey = "Testing:SignInSeam";

    /// <summary>The one log line before the API exits.</summary>
    public const string RefusalMessage =
        "The API won't start: " + E2EModeKey + " is on outside Development and Testing. The testing sign-in seam can't run here.";

    /// <summary>FR-539 (pure).</summary>
    public static TestingSeamDecision Decide(string environmentName, bool e2eMode)
    {
        if (string.Equals(environmentName, "Testing", StringComparison.OrdinalIgnoreCase))
        {
            return TestingSeamDecision.Mapped;
        }

        if (!e2eMode)
        {
            return TestingSeamDecision.NotMapped;
        }

        return string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase)
            ? TestingSeamDecision.Mapped
            : TestingSeamDecision.Refused;
    }

    /// <summary>The decision for this host's configuration (<see cref="TestingSeamDecision.NotMapped"/> while the build
    /// writes the contract).</summary>
    public static TestingSeamDecision Decide(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);
        return WebSignInRules.IsBuildTimeGeneration
            ? TestingSeamDecision.NotMapped
            : Decide(environment.EnvironmentName, configuration.GetValue<bool>(E2EModeKey));
    }

    public static IEndpointRouteBuilder MapTestingSignIn(this IEndpointRouteBuilder app)
    {
        app.MapPost(Route, SignInAsync)
            .WithTags("Testing")
            .AllowAnonymous()
            .SkipAntiforgery()
            .ExcludeFromDescription();
        return app;
    }

    /// <summary>Signs in as <c>email</c> (the <c>tevrin.auth</c> cookie and a new XSRF token, as the real callback does),
    /// creating the account first (with the password, if given) when there is none: 201, else 200.</summary>
    private static async Task<Results<Ok<UserDto>, Created<UserDto>, ValidationProblem, ProblemHttpResult>> SignInAsync(
        TestingSignInRequest request,
        UserManager<AppUser> users,
        TevrinAccounts accounts,
        AccountService session,
        HttpContext http,
        IAvatarStore avatars,
        ILoggerFactory loggers,
        CancellationToken cancellationToken)
    {
        var email = request.Email.Trim();
        if (await users.FindByEmailAsync(email) is { } existing)
        {
            await session.SignInAsync(http, existing);
            return TypedResults.Ok(UserDto.From(existing, await avatars.FindHashAsync(existing.Id, cancellationToken)));
        }

        var result = await accounts.RegisterAsync(email, string.IsNullOrWhiteSpace(request.Name) ? "Test User" : request.Name, request.Password ?? DefaultPassword, cancellationToken);
        if (result.User is not { } user)
        {
            return ApiProblems.Validation(result.FieldErrors.ToDictionary(e => e.Key, e => e.Value));
        }

        LogCreated(loggers.CreateLogger(typeof(TestingSignIn)), user.Id);
        await session.SignInAsync(http, user);
        return TypedResults.Created("/api/auth/me", UserDto.From(user));
    }

    /// <summary>The password of an account the seam creates when none is given (tests that later sign in on <c>auth</c>
    /// pass their own).</summary>
    public const string DefaultPassword = "Passw0rd-test";

    [LoggerMessage(Level = LogLevel.Warning, Message = "Testing sign-in seam created user {UserId}")]
    private static partial void LogCreated(ILogger logger, Guid userId);
}

/// <summary>The testing seam's body: the account's email, and for a new account its name and password.</summary>
public sealed record TestingSignInRequest
{
    [Required]
    [EmailAddress]
    [MaxLength(TevrinAccounts.MaxEmailLength)]
    public string Email { get; init; } = string.Empty;

    [MaxLength(TevrinAccounts.MaxNameLength)]
    public string? Name { get; init; }

    [MaxLength(TevrinAccounts.MaxPasswordLength)]
    public string? Password { get; init; }
}
