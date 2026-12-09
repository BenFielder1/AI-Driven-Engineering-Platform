using System.Net;
using System.Text;
using Tevrin.Engine.Runtime.Tools;

namespace Tevrin.IntegrationTests.Support;

/// <summary>
/// FR-456, FR-457 (1.0.0 M91): no test resolves a real host or sends a tool request. Every host resolves to a public
/// documentation address, except hosts under <c>internal.</c>, which resolve to <c>10.0.0.5</c> (§4.107 row 3).
/// </summary>
public sealed class StubToolResolver : IHostAddressResolver
{
    public static readonly IPAddress Public = IPAddress.Parse("93.184.216.34");

    public Task<IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) =>
        Task.FromResult(host.StartsWith("internal.", StringComparison.OrdinalIgnoreCase) ? [IPAddress.Parse("10.0.0.5")] : new[] { Public });
}

/// <summary>The default tool transport in tests: it never sends (a connection error, so the call is <c>UNREACHABLE</c>).</summary>
public sealed class NoNetworkToolTransport : IHttpToolTransport
{
    public Task<HttpToolResponse> SendAsync(HttpRequestMessage request, IReadOnlyList<IPAddress> addresses, int maxResponseBytes, CancellationToken cancellationToken) =>
        Task.FromException<HttpToolResponse>(new HttpRequestException(HttpRequestError.ConnectionError, "Tests never send tool requests."));
}

/// <summary>An in-process tool server: it records each request (headers as sent, so a test can check the secret arrived)
/// and answers with <see cref="Status"/> and <see cref="Body"/>.</summary>
public sealed class ScriptedToolTransport : IHttpToolTransport
{
    private readonly List<(string Method, Uri Uri, Dictionary<string, string> Headers)> _sent = [];
    private readonly List<byte[]> _bodies = [];
    private readonly Lock _gate = new();

    public int Status { get; set; } = 200;

    public string Body { get; set; } = """{"ok":true}""";

    public IReadOnlyList<(string Method, Uri Uri, Dictionary<string, string> Headers)> Sent
    {
        get
        {
            lock (_gate)
            {
                return [.. _sent];
            }
        }
    }

    /// <summary>The request bodies, in the order sent (empty for a request without one), e.g. an app webhook's signed JSON.</summary>
    public IReadOnlyList<byte[]> Bodies
    {
        get
        {
            lock (_gate)
            {
                return [.. _bodies];
            }
        }
    }

    public async Task<HttpToolResponse> SendAsync(HttpRequestMessage request, IReadOnlyList<IPAddress> addresses, int maxResponseBytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var body = request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync(cancellationToken);
        lock (_gate)
        {
            _sent.Add((request.Method.Method, request.RequestUri!, request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase)));
            _bodies.Add(body);
        }

        return new HttpToolResponse(Status, "application/json", Encoding.UTF8.GetBytes(Body), TooLarge: false);
    }
}
