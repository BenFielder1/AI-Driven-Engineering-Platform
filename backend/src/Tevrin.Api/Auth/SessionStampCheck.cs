using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Tevrin.Infrastructure.Persistence;

namespace Tevrin.Api.Auth;

/// <summary>
/// FR-588 (1.1.0): a browser session (<c>tevrin.auth</c>) ends as soon as its account's security stamp changes. A password
/// change on <c>auth</c> changes it, so every other session of the account gets 401 on its next request, not up to
/// 30 minutes later (Identity's own validator interval). The check is one primary-key read of <c>users.security_stamp</c>
/// per cookie-authenticated request; a missing account or stamp, or a different stamp, rejects the principal and clears
/// the cookie. Identity's validator then runs as before (it refreshes the principal every 30 minutes).
/// </summary>
public static class SessionStampCheck
{
    public static async Task ValidatePrincipalAsync(CookieValidatePrincipalContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var principal = context.Principal;
        var services = context.HttpContext.RequestServices;
        var claimType = services.GetRequiredService<IOptions<IdentityOptions>>().Value.ClaimsIdentity.SecurityStampClaimType;
        var cookieStamp = principal?.FindFirst(claimType)?.Value;
        if (principal?.GetUserId() is not { } userId || cookieStamp is null)
        {
            await RejectAsync(context);
            return;
        }

        var stamp = await services.GetRequiredService<TevrinDbContext>().Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => u.SecurityStamp)
            .FirstOrDefaultAsync(context.HttpContext.RequestAborted);
        if (!string.Equals(stamp, cookieStamp, StringComparison.Ordinal))
        {
            await RejectAsync(context);
            return;
        }

        await SecurityStampValidator.ValidatePrincipalAsync(context);
    }

    private static async Task RejectAsync(CookieValidatePrincipalContext context)
    {
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync(context.Scheme.Name);
    }
}
