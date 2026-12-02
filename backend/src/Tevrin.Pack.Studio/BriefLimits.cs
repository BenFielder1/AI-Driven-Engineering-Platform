using System.Globalization;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Pack.Studio;

/// <summary>
/// §5.2: the content brief's limit that its JSON Schema can't express: the sources' texts hold at most
/// <see cref="MaxTotalCharacters"/> characters in all (each is at most 50,000, and there are 1–20, which the schema checks).
/// The spec gives no rule id or behaviour, so a brief over the limit fails <c>scout</c>'s requires-guard before any agent
/// runs, as careers' <c>careers.master-cv-valid</c> does.
/// </summary>
public static class BriefLimits
{
    public const int MaxTotalCharacters = 200_000;

    /// <summary>One finding when the sources' texts hold more than <see cref="MaxTotalCharacters"/> characters, else none.</summary>
    public static IReadOnlyList<string> Check(ContentBrief brief)
    {
        ArgumentNullException.ThrowIfNull(brief);
        long total = brief.Sources.Sum(s => (long)s.Text.Length);
        return total > MaxTotalCharacters
            ? [string.Create(CultureInfo.InvariantCulture, $"content_brief: the sources hold {total:N0} characters in all; paste at most {MaxTotalCharacters:N0}")]
            : [];
    }
}

/// <summary>§5.2: <c>studio.brief-limits</c>, the engine adapter of <see cref="BriefLimits"/> (a requires-guard on
/// <c>scout</c>). An unmet limit fails the stage with its reason, before the topic scout is called.</summary>
public sealed class BriefLimitsGuard(IStudioInputsSource inputs) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var brief = await inputs.ReadArtifactAsync(context.RunId, StudioArtifacts.ContentBrief, cancellationToken).ConfigureAwait(false);
        if (brief is null)
        {
            return GuardResult.Fail("studio.brief-limits: the run has no content_brief.");
        }

        try
        {
            var findings = BriefLimits.Check(ContentBrief.Read(brief));
            return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("studio.brief-limits: " + e.Message);
        }
    }
}
