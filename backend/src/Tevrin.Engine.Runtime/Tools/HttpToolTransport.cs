using System.Net;
using System.Net.Sockets;
using Tevrin.Engine.Domain.Packs;

namespace Tevrin.Engine.Runtime.Tools;

/// <summary>
/// FR-456, §4.107 (1.0.0): the instance settings of HTTP tools (section <c>Tools:Http</c>). <see cref="DeniedHosts"/> are
/// refused with their subdomains; <see cref="AllowPrivateNetworks"/> (default <c>false</c>; <c>true</c> in Development) lets
/// a tool call a non-public address, e.g. a service on the developer's machine. The limits are §4.107's (D-1.0.0-28).
/// </summary>
public sealed class HttpToolOptions
{
    public const string SectionName = "Tools:Http";

    public IList<string> DeniedHosts { get; set; } = [];

    public bool AllowPrivateNetworks { get; set; }
}

/// <summary>FR-456, §4.107 rule 2: resolves a tool's host once (injectable, so tests never use real DNS).</summary>
public interface IHostAddressResolver
{
    Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken);
}

/// <summary>The system resolver.</summary>
public sealed class DnsHostAddressResolver : IHostAddressResolver
{
    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) => Dns.GetHostAddressesAsync(host, cancellationToken);
}

/// <summary>An HTTP tool's response: its status, content type and body (at most the cap; <see cref="TooLarge"/> when the
/// body was longer, in which case <see cref="Body"/> is empty).</summary>
public sealed record HttpToolResponse(int Status, string? ContentType, byte[] Body, bool TooLarge);

/// <summary>
/// FR-456, §4.107: sends one request to the first of <c>addresses</c> that accepts a connection, all checked by the caller,
/// and never to another: the transport
/// mustn't resolve the host again (DNS rebinding), follow a redirect or use a proxy. The TLS name is still the URL's host.
/// </summary>
public interface IHttpToolTransport
{
    Task<HttpToolResponse> SendAsync(HttpRequestMessage request, IReadOnlyList<IPAddress> addresses, int maxResponseBytes, CancellationToken cancellationToken);
}

/// <summary>
/// The real transport: a <see cref="SocketsHttpHandler"/> per call whose connect callback opens the socket to the checked
/// addresses in turn (port 443), with redirects, cookies, proxies and decompression off. The body is read up to the cap before the
/// handler is disposed.
/// </summary>
public sealed class SocketsHttpToolTransport : IHttpToolTransport
{
    public async Task<HttpToolResponse> SendAsync(HttpRequestMessage request, IReadOnlyList<IPAddress> addresses, int maxResponseBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(addresses);
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = false,
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = HttpToolRules.Timeout,
            ConnectCallback = (_, token) => ConnectAsync(addresses, token),
        };
        using var invoker = new HttpMessageInvoker(handler, disposeHandler: true);
        return await HttpToolTransports.SendAsync(invoker, request, maxResponseBytes, cancellationToken);
    }

    /// <summary>A socket to the first checked address that accepts; the last failure when none does.</summary>
    private static async ValueTask<Stream> ConnectAsync(IReadOnlyList<IPAddress> addresses, CancellationToken cancellationToken)
    {
        SocketException? last = null;
        foreach (var address in addresses)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, HttpToolRules.HttpsPort), cancellationToken);
                return new NetworkStream(socket, ownsSocket: true);
            }
            catch (SocketException ex)
            {
                socket.Dispose();
                last = ex;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        throw last ?? new SocketException((int)SocketError.HostNotFound);
    }
}

/// <summary>Sending through a message invoker and reading the body up to a cap (shared by the real transport and tests).</summary>
public static class HttpToolTransports
{
    public static async Task<HttpToolResponse> SendAsync(HttpMessageInvoker invoker, HttpRequestMessage request, int maxResponseBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(invoker);
        ArgumentNullException.ThrowIfNull(request);
        using var response = await invoker.SendAsync(request, cancellationToken);
        var status = (int)response.StatusCode;
        var contentType = response.Content.Headers.ContentType?.ToString();
        if (response.Content.Headers.ContentLength is { } length && length > maxResponseBytes)
        {
            return new HttpToolResponse(status, contentType, [], TooLarge: true);
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        var buffer = new byte[maxResponseBytes + 1];
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer.AsMemory(read, buffer.Length - read), cancellationToken);
            if (n == 0)
            {
                break;
            }

            read += n;
        }

        return read > maxResponseBytes
            ? new HttpToolResponse(status, contentType, [], TooLarge: true)
            : new HttpToolResponse(status, contentType, buffer[..read], TooLarge: false);
    }
}
