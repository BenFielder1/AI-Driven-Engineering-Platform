using System.Net;
using System.Net.Sockets;

namespace Tevrin.Engine.Domain.Packs;

/// <summary>
/// FR-456, §4.107 rule 2 (1.0.0): which addresses an HTTP tool may connect to. Pure: the host's resolution is the runtime's
/// (resolved once; the connection goes to the checked address, so a second lookup can't rebind it). An address is public
/// unless it is in one of the ranges below, or an IPv4-mapped, IPv4-compatible, NAT64 or 6to4 form of one:
/// <list type="bullet">
/// <item>IPv4: unspecified and "this network" (0/8), private (10/8, 172.16/12, 192.168/16), CGNAT (100.64/10), loopback
/// (127/8), link-local and cloud metadata (169.254/16, so 169.254.169.254), IETF protocol assignments (192.0.0/24), benchmark
/// (198.18/15), multicast (224/4), reserved and broadcast (240/4).</item>
/// <item>IPv6: unspecified (<c>::</c>), loopback (<c>::1</c>), discard (<c>100::/64</c>), Teredo (<c>2001::/32</c>, which
/// hides an IPv4 address), unique-local (<c>fc00::/7</c>), link-local (<c>fe80::/10</c>), site-local (<c>fec0::/10</c>) and
/// multicast (<c>ff00::/8</c>).</item>
/// </list>
/// </summary>
public static class HttpToolAddresses
{
    /// <summary>Whether a tool may connect to <paramref name="address"/>.</summary>
    public static bool IsPublic(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return IsPublicV4(address.GetAddressBytes());
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return false;
        }

        var b = address.GetAddressBytes();

        // ::ffff:a.b.c.d (mapped) and ::a.b.c.d (compatible, deprecated) carry an IPv4 address; :: and ::1 are in ::/96
        // too, as 0.0.0.0 and 0.0.0.1, which are in 0/8.
        if (IsZero(b, 0, 10) && ((b[10] == 0xff && b[11] == 0xff) || (b[10] == 0 && b[11] == 0)))
        {
            return IsPublicV4(b[12..16]);
        }

        // NAT64: 64:ff9b::/96 (well-known) translates to the IPv4 address in its last 32 bits; 64:ff9b:1::/48 (local-use,
        // RFC 8215) is a network's own translator, so it is never public.
        if (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xff && b[3] == 0x9b)
        {
            return !(b[4] == 0x00 && b[5] == 0x01) && IsPublicV4(b[12..16]);
        }

        // 6to4 2002::/16 embeds an IPv4 address in bits 16–47.
        if (b[0] == 0x20 && b[1] == 0x02)
        {
            return IsPublicV4(b[2..6]);
        }

        return !(
            (b[0] == 0x01 && b[1] == 0x00 && IsZero(b, 2, 6)) // 100::/64 discard
            || (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x00) // 2001::/32 Teredo
            || (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x00 && b[3] == 0x02 && b[4] == 0x00 && b[5] == 0x00) // 2001:2::/48 benchmarking
            || (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0d && b[3] == 0xb8) // 2001:db8::/32 documentation
            || (b[0] & 0xfe) == 0xfc // fc00::/7 unique-local
            || (b[0] == 0xfe && (b[1] & 0xc0) == 0x80) // fe80::/10 link-local
            || (b[0] == 0xfe && (b[1] & 0xc0) == 0xc0) // fec0::/10 site-local
            || b[0] == 0xff); // ff00::/8 multicast
    }

    /// <summary>
    /// Whether <paramref name="host"/> is <paramref name="denied"/> or one of its subdomains (case-insensitive;
    /// <c>Tools:Http:DeniedHosts</c>).
    /// </summary>
    public static bool IsDenied(string host, IEnumerable<string> denied)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(denied);
        var name = host.TrimEnd('.');
        return denied
            .Select(d => d.Trim().TrimEnd('.'))
            .Where(d => d.Length > 0)
            .Any(d => string.Equals(name, d, StringComparison.OrdinalIgnoreCase)
                || name.EndsWith("." + d, StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsPublicV4(byte[] b) =>
        !(b[0] == 0 // 0/8
          || b[0] == 10 // 10/8
          || (b[0] == 100 && (b[1] & 0xc0) == 64) // 100.64/10
          || b[0] == 127 // 127/8
          || (b[0] == 169 && b[1] == 254) // 169.254/16
          || (b[0] == 172 && (b[1] & 0xf0) == 16) // 172.16/12
          || (b[0] == 192 && b[1] == 0 && b[2] == 0) // 192.0.0/24
          || (b[0] == 192 && b[1] == 0 && b[2] == 2) // 192.0.2/24 TEST-NET-1
          || (b[0] == 192 && b[1] == 88 && b[2] == 99) // 192.88.99/24 6to4 relay anycast
          || (b[0] == 198 && b[1] == 51 && b[2] == 100) // 198.51.100/24 TEST-NET-2
          || (b[0] == 203 && b[1] == 0 && b[2] == 113) // 203.0.113/24 TEST-NET-3
          || (b[0] == 192 && b[1] == 168) // 192.168/16
          || (b[0] == 198 && (b[1] & 0xfe) == 18) // 198.18/15
          || b[0] >= 224); // 224/4 multicast, 240/4 reserved and broadcast

    private static bool IsZero(byte[] bytes, int start, int count)
    {
        for (var i = start; i < start + count; i++)
        {
            if (bytes[i] != 0)
            {
                return false;
            }
        }

        return true;
    }
}
