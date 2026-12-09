using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.ConsumerApi.Security;
using Tevrin.Platform.Domain.Access;

namespace Tevrin.UnitTests.Consumer;

/// <summary>FR-489, FR-490, §4.111 check 1 (1.0.0, M103): the filter asks OpenIddict Validation's scheme whether the token
/// is valid. A valid token's identity carries the token handler's authentication type ("AuthenticationTypes.Federation"),
/// not the scheme name, and must still pass (M103a review).</summary>
public class ConsumerTokenStateTests
{
    private sealed class FakeAuthentication(AuthenticateResult result) : IAuthenticationService
    {
        public string? AskedScheme { get; private set; }

        public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
        {
            AskedScheme = scheme;
            return Task.FromResult(result);
        }

        public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;

        public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;

        public Task SignInAsync(HttpContext context, string? scheme, ClaimsPrincipal principal, AuthenticationProperties? properties) => Task.CompletedTask;

        public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) => Task.CompletedTask;
    }

    private static (DefaultHttpContext Http, FakeAuthentication Auth) Context(AuthenticateResult result, string? authorization)
    {
        var auth = new FakeAuthentication(result);
        var http = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddSingleton<IAuthenticationService>(auth).BuildServiceProvider(),
        };
        if (authorization is not null)
        {
            http.Request.Headers.Authorization = authorization;
        }

        return (http, auth);
    }

    [Fact]
    public async Task FR489_a_token_the_scheme_accepts_is_valid_whatever_the_identitys_authentication_type()
    {
        var principal = new ClaimsPrincipal(new ClaimsIdentity([new Claim("client_id", "app_1")], "AuthenticationTypes.Federation"));
        var (http, auth) = Context(
            AuthenticateResult.Success(new AuthenticationTicket(principal, ConsumerTokenValidation.Scheme)), "Bearer abc.def.ghi");

        Assert.Equal(ConsumerTokenState.Valid, await ConsumerAuthorizationFilter.ReadTokenStateAsync(http));
        Assert.Equal(ConsumerTokenValidation.Scheme, auth.AskedScheme);
        Assert.Equal("app_1", ConsumerCallers.ClientId(http.User));
    }

    [Fact]
    public async Task FR489_a_bearer_token_the_scheme_refuses_is_invalid() =>
        Assert.Equal(
            ConsumerTokenState.Invalid,
            await ConsumerAuthorizationFilter.ReadTokenStateAsync(Context(AuthenticateResult.Fail("expired"), "Bearer abc").Http));

    [Theory]
    [InlineData(null)]
    [InlineData("Basic YTpi")]
    [InlineData("Bearer ")]
    public async Task FR489_no_bearer_token_is_missing(string? authorization) =>
        Assert.Equal(
            ConsumerTokenState.Missing,
            await ConsumerAuthorizationFilter.ReadTokenStateAsync(Context(AuthenticateResult.NoResult(), authorization).Http));
}
