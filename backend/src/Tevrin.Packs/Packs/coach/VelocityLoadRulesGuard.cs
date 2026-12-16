using System.Text.Json;
using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Coach;

/// <summary>
/// FR-340: what <see cref="VelocityLoadRulesGuard"/> reads besides the stage output, for a run pinned to the 0.8.0–0.9.0
/// <c>impulse-coach</c> definition (version 1), whose <c>validate:</c> entry declares no inputs: the host supplies the
/// run's pinned <c>athlete_profile</c> (FR-352) and the recent <c>session_log</c> versions from its artifact store. From
/// version 2 the guard reads them through its declared inputs (FR-509, §4.121) and this source isn't called.
/// </summary>
public interface IVelocityInputsSource
{
    /// <summary>The run's athlete profile and session logs, or <c>null</c> when the run has no athlete profile.</summary>
    Task<VelocityInputs?> ReadAsync(GuardContext context, CancellationToken cancellationToken);
}

/// <summary>The run's <c>athlete_profile</c> JSON and its <c>session_log</c> versions' JSON (the last 4 weeks of
/// actuals; any order, duplicate sessions count once).</summary>
public sealed record VelocityInputs(string AthleteProfile, IReadOnlyList<string> SessionLogs)
{
    /// <summary>FR-509: the declared input holding the pinned <c>athlete_profile</c> (optional: <c>null</c> when unpinned).</summary>
    public const string ProfileInput = "athlete_profile";

    /// <summary>FR-509: the declared input holding every locked or superseded <c>session_log</c> version, oldest first.</summary>
    public const string SessionLogsInput = "session_logs";

    /// <summary>
    /// FR-509, §4.121: the inputs from the guard's <see cref="DeclaredInputsFact"/>, or <c>null</c> when the profile is
    /// <c>null</c>. Each content is passed to <see cref="VelocityRules"/> as its JSON text (content that didn't parse as JSON
    /// is a JSON string, passed as the original text), so the findings are those of the host-read inputs.
    /// </summary>
    public static VelocityInputs? From(DeclaredInputsFact declared)
    {
        ArgumentNullException.ThrowIfNull(declared);
        if (declared[ProfileInput] is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } profile)
        {
            var logs = declared[SessionLogsInput] is { ValueKind: JsonValueKind.Array } versions
                ? versions.EnumerateArray().Select(v => Text(v.GetProperty("content"))).ToList()
                : [];
            return new VelocityInputs(Text(profile), logs);
        }

        return null;
    }

    private static string Text(JsonElement content) =>
        content.ValueKind == JsonValueKind.String ? content.GetString()! : content.GetRawText();
}

/// <summary>FR-340: <c>coach.velocity-load-rules</c>, the engine adapter of <see cref="VelocityRules"/>. It fails with one
/// reason per finding, which the engine feeds back to the programme planner's next attempt. It stays compiled (§4.121) and
/// reads the profile and session logs through its declared inputs (FR-509, <see cref="VelocityInputs.From"/>); a run pinned
/// to version 1, whose entry declares none, reads them from <paramref name="inputs"/> as in 0.9.0.</summary>
public sealed class VelocityLoadRulesGuard(IVelocityInputsSource inputs) : IGuard
{
    public async Task<GuardResult> EvaluateAsync(GuardContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Facts.Get<StageOutputFact>() is not { } output)
        {
            return GuardResult.Fail("coach.velocity-load-rules: there is no plan_draft to check.");
        }

        var read = context.Facts.Get<DeclaredInputsFact>() is { } declared
            ? VelocityInputs.From(declared)
            : await inputs.ReadAsync(context, cancellationToken).ConfigureAwait(false);
        if (read is null)
        {
            return GuardResult.Fail("coach.velocity-load-rules: the run has no athlete_profile.");
        }

        IReadOnlyList<string> findings;
        try
        {
            findings = VelocityRules.Check(output.Content, read.AthleteProfile, read.SessionLogs);
        }
        catch (FormatException e)
        {
            return GuardResult.Fail("coach.velocity-load-rules: " + e.Message);
        }

        return findings.Count == 0 ? GuardResult.Pass : GuardResult.Fail([.. findings]);
    }
}
