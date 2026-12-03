using Tevrin.Hosting;

namespace Tevrin.Api.Logging;

/// <summary>
/// NFR-SEC: request paths as they may be logged or traced. The one-click approval route carries a bearer credential in
/// its path (<c>/api/approvals/{token}</c>, FR-48), so its token segment is replaced with <see cref="Redacted"/>. The
/// request scope and spans redact through <see cref="SensitivePaths"/> (Tevrin.Hosting) with <see cref="Prefixes"/>.
/// </summary>
public static class LogPaths
{
    public const string Redacted = SensitivePaths.Redacted;

    /// <summary>The API's credential routes: the token after <c>/api/approvals</c>.</summary>
    public static IReadOnlyList<string> Prefixes { get; } = ["/api/approvals"];

    private static readonly SensitivePaths Paths = new(Prefixes);

    /// <summary>Whether <paramref name="path"/> carries an approval token.</summary>
    public static bool IsSensitive(PathString path) => Paths.IsSensitive(path);

    /// <summary><paramref name="path"/> with an approval token replaced: <c>/api/approvals/[redacted]</c> (plus any sub-path).</summary>
    public static string Redact(PathString path) => Paths.Redact(path);
}
