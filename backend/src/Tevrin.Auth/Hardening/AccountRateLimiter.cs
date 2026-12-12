using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;
using Tevrin.Auth.Configuration;

namespace Tevrin.Auth.Hardening;

/// <summary>The account forms whose posts are limited per client IP (FR-533).</summary>
public enum AccountAction
{
    SignIn,
    Register,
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
                k.Item1 == AccountAction.SignIn ? settings.SignInPerIpPerMinute : settings.AccountRegisterPerIpPerMinute,
                TimeSpan.FromMinutes(1))));
    }

    /// <summary>One permit for <paramref name="action"/> from <paramref name="http"/>'s client IP.</summary>
    public RateLimitLease Acquire(AccountAction action, HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return _limiter.AttemptAcquire((action, http.Connection.RemoteIpAddress?.ToString() ?? "unknown"));
    }

    public void Dispose() => _limiter.Dispose();
}
