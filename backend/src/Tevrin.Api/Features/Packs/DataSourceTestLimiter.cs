using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;
using Tevrin.Api.Auth;

namespace Tevrin.Api.Features.Packs;

/// <summary>
/// FR-457, FR-516, §4.120: a rule test that sends real requests (a data source on pasted inputs) is held to the tool
/// tester's limit, <c>RateLimits:ToolTestPerMinute</c> per user (a fixed 1-minute window), on top of the rule tester's own.
/// Offline tests (a computation, a check, a data source's saved example) aren't counted.
/// </summary>
internal sealed class DataSourceTestLimiter(IOptions<TevrinAuthOptions> options) : IDisposable
{
    private readonly PartitionedRateLimiter<string> _limiter = PartitionedRateLimiter.Create<string, string>(user =>
        RateLimitPartition.GetFixedWindowLimiter(user, _ => AuthSetup.PerMinute(options.Value.RateLimits.ToolTestPerMinute)));

    /// <summary>Whether <paramref name="user"/> may send one more test request now.</summary>
    public bool TryAcquire(string user)
    {
        using var lease = _limiter.AttemptAcquire(user);
        return lease.IsAcquired;
    }

    public void Dispose() => _limiter.Dispose();
}
