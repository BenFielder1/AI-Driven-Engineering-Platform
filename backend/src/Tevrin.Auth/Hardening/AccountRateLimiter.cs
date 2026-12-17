using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;
using Tevrin.Auth.Configuration;

namespace Tevrin.Auth.Hardening;

/// <summary>The account forms whose posts are limited per client IP (FR-533).</summary>
public enum AccountAction
{
    SignIn,
    Register,

    /// <summary>FR-537, §4.125: an unknown sign-in ticket at <c>/account/external</c> (10 a minute per IP).</summary>
    UnknownTicket,

    /// <summary>FR-588 (1.1.0): a post of <c>/account/password</c> (the sign-in limit per IP).</summary>
    PasswordChange,
}

/// <summary>
/// FR-533: 5 password sign-ins and 5 registrations a minute per client IP (fixed windows, in memory, per process),
/// counted when the form is posted. The page answers 429 itself, with the copy of §7.2, so the person stays on the form.
/// Behind the platform edge the IP comes from <c>X-Forwarded-For</c> (Tevrin.Hosting).
/// </summary>
public sealed class AccountRateLimiter : IDisposable
{
    private readonly PartitionedRateLimiter<(AccountAction Action, string Address)> _limiter;

    public AccountRateLimiter(IOptions<AuthServerOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var settings = options.Value.RateLimits;
        _limiter = PartitionedRateLimiter.Create<(AccountAction Action, string Address), (AccountAction, string)>(key =>
            RateLimitPartition.GetFixedWindowLimiter(key, k => AuthRateLimits.WindowOptions(
                k.Item1 switch
                {
                    AccountAction.SignIn or AccountAction.PasswordChange => settings.SignInPerIpPerMinute,
                    AccountAction.UnknownTicket => settings.UnknownTicketPerIpPerMinute,
                    _ => settings.AccountRegisterPerIpPerMinute,
                },
                TimeSpan.FromMinutes(1))));
    }

    /// <summary>Whether <paramref name="http"/>'s client IP has no permit left for <paramref name="action"/> (nothing is
    /// counted).</summary>
    public bool IsExhausted(AccountAction action, HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return _limiter.GetStatistics(Key(action, http)) is { CurrentAvailablePermits: <= 0 };
    }

    private static (AccountAction, string) Key(AccountAction action, HttpContext http) =>
        (action, http.Connection.RemoteIpAddress?.ToString() ?? "unknown");

    /// <summary>One permit for <paramref name="action"/> from <paramref name="http"/>'s client IP.</summary>
    public RateLimitLease Acquire(AccountAction action, HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return _limiter.AttemptAcquire(Key(action, http));
    }

    public void Dispose() => _limiter.Dispose();
}
