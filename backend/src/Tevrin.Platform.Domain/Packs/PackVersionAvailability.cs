using Tevrin.Engine.Domain.Common;

namespace Tevrin.Platform.Domain.Packs;

/// <summary>A published or withdrawn version of a pack, as a run start sees it.</summary>
public sealed record PackVersionCandidate(string Version, bool Withdrawn);

/// <summary>
/// FR-481, §4.104 (1.0.0): which published version a new run of a pack uses, where a version is chosen (an app's run, M103):
/// the one asked for, or else the latest published one. A withdrawn pack, a withdrawn version, a version the pack never
/// published (or text that isn't one) and a pack with nothing published left are refused with 409
/// <c>PACK_VERSION_UNAVAILABLE</c>. Draft runs in the publisher's own engine project don't choose a version (they pin the
/// draft snapshot, FR-466) and aren't affected; active runs keep their pinned version and finish.
/// </summary>
public static class PackVersionAvailability
{
    public const string Field = "version";

    /// <summary>The version a new run uses, or 409 <c>PACK_VERSION_UNAVAILABLE</c>.</summary>
    public static Result<string> Choose(bool packWithdrawn, IReadOnlyList<PackVersionCandidate> versions, string? requested)
    {
        ArgumentNullException.ThrowIfNull(versions);
        if (packWithdrawn)
        {
            return Unavailable("This workflow has been withdrawn by its publisher.");
        }

        if (!string.IsNullOrWhiteSpace(requested))
        {
            var wanted = PackVersionNumber.Parse(requested);
            var match = wanted.IsSuccess
                ? versions.FirstOrDefault(v => PackVersionNumber.Parse(v.Version) is { IsSuccess: true } parsed && parsed.Value == wanted.Value)
                : null;
            return match is { Withdrawn: false }
                ? Result.Success(match.Version)
                : Unavailable(match is null ? $"Version '{requested.Trim()}' doesn't exist." : $"Version {match.Version} has been withdrawn.");
        }

        var latest = PackVersionNumber.Highest(versions.Where(v => !v.Withdrawn).Select(v => v.Version));
        return latest is null ? Unavailable("This workflow has no published version.") : Result.Success(latest.ToString());
    }

    private static Result<string> Unavailable(string message) =>
        Result.Failure<string>(new DomainError(EngineErrorCodes.PackVersionUnavailable, message) { Field = Field });
}
