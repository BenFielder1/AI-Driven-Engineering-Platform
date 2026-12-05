using System.Net;
using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Engine.Runtime.Tools;

/// <summary>
/// FR-456, FR-516, §4.107 rule 2 (1.0.0): the address check every outgoing request of a pack makes before connecting (an
/// HTTP tool's and a data source's): a denied host (<see cref="HttpToolOptions.DeniedHosts"/>, with its subdomains) is
/// blocked; the host is resolved once (a literal address isn't), and every address must be public unless
/// <see cref="HttpToolOptions.AllowPrivateNetworks"/>. The request then goes to the checked addresses only.
/// </summary>
public static class HttpAddressCheck
{
    /// <summary>The addresses the request may go to, or why it is blocked (no request may be sent), or why the host
    /// couldn't be resolved.</summary>
    public static async Task<(IReadOnlyList<IPAddress>? Addresses, string? Blocked, string? Unreachable)> CheckAsync(
        IHostAddressResolver resolver, HttpToolOptions settings, TimeProvider time, string host, IPAddress? literal, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(resolver);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(host);
        if (HttpToolAddresses.IsDenied(host, settings.DeniedHosts))
        {
            return (null, $"The host '{host}' is denied on this instance.", null);
        }

        IPAddress[] addresses;
        if (literal is not null)
        {
            addresses = [literal];
        }
        else
        {
            try
            {
                using var timeout = new CancellationTokenSource(HttpToolRules.Timeout, time);
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
                addresses = await resolver.ResolveAsync(host, linked.Token);
            }
            catch (Exception ex) when (ex is System.Net.Sockets.SocketException or ArgumentException
                || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                return (null, null, $"The host '{host}' couldn't be resolved.");
            }
        }

        if (addresses.Length == 0)
        {
            return (null, null, $"The host '{host}' couldn't be resolved.");
        }

        if (!settings.AllowPrivateNetworks && addresses.FirstOrDefault(a => !HttpToolAddresses.IsPublic(a)) is not null)
        {
            return (null, $"The host '{host}' resolves to an address that isn't public, so no request was sent.", null);
        }

        return (addresses, null, null);
    }
}
