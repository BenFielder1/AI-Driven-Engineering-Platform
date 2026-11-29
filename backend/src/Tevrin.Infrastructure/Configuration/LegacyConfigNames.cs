using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Tevrin.Infrastructure.Configuration;

/// <summary>One renamed configuration key: <paramref name="NewKey"/> is the name read, <paramref name="OldKey"/> the
/// pre-0.8.0 name that is no longer read (FR-368, §4.85). Keys use the <c>:</c> form; the env var form uses <c>__</c>.</summary>
public sealed record LegacyConfigName(string NewKey, string OldKey)
{
    public string NewEnvName => NewKey.Replace(":", "__", StringComparison.Ordinal);

    public string OldEnvName => OldKey.Replace(":", "__", StringComparison.Ordinal);

    /// <summary>How a log line names the old key and its rename: both forms when they differ.</summary>
    public string Rename => $"{Display(OldKey, OldEnvName)} -> {Display(NewKey, NewEnvName)}";

    private static string Display(string key, string envName) =>
        string.Equals(key, envName, StringComparison.Ordinal) ? key : $"{key} ({envName})";
}

/// <summary>How a renamed key resolved in a configuration.</summary>
public enum LegacyConfigUse
{
    /// <summary>The old key isn't set: nothing to report.</summary>
    None,

    /// <summary>Only the old key is set: the API refuses to start (FR-368), since its value would be lost silently.</summary>
    OldOnly,

    /// <summary>Both are set: the new key is used and the old one is ignored, with a startup warning.</summary>
    OldIgnored,
}

/// <summary>
/// FR-368 (§4.85, amends FR-325): the config names renamed from Aide to Tevrin in 0.8.0. From 0.9.0 the old names are no
/// longer read. So that a missed rename can't quietly lose the database, an old name set without its new name stops the
/// API at startup with one error line naming both. When both are set the new name is used and the old one gets a
/// warning. An empty value counts as unset. The old names are kept here (and only here) so the refusal can name them.
/// </summary>
public static partial class LegacyConfigNames
{
    /// <summary>The release that stopped reading the old names.</summary>
    public const string RemovedIn = "0.9.0";

    public static readonly LegacyConfigName ConnectionString = new(
        $"ConnectionStrings:{DependencyInjection.ConnectionStringName}",
        "ConnectionStrings:Aide");

    /// <summary>The data folder (keys, workspaces) of the API container, read by <c>entrypoint.sh</c>.</summary>
    public static readonly LegacyConfigName DataDir = new("TEVRIN_DATA_DIR", "AIDE_DATA_DIR");

    /// <summary>The E2E import root, read by the E2E seed scripts.</summary>
    public static readonly LegacyConfigName ImportRoot = new("TEVRIN_IMPORT_ROOT", "AIDE_IMPORT_ROOT");

    /// <summary>The E2E deploy switch, read by <c>deploy-local.sh</c>.</summary>
    public static readonly LegacyConfigName E2E = new("TEVRIN_E2E", "AIDE_E2E");

    /// <summary>Every retired name the API checks at startup.</summary>
    public static readonly IReadOnlyList<LegacyConfigName> All = [ConnectionString, DataDir, ImportRoot, E2E];

    public static LegacyConfigUse Classify(IConfiguration configuration, LegacyConfigName name)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(name);
        if (NonEmpty(configuration[name.OldKey]) is null)
        {
            return LegacyConfigUse.None;
        }

        return NonEmpty(configuration[name.NewKey]) is null ? LegacyConfigUse.OldOnly : LegacyConfigUse.OldIgnored;
    }

    /// <summary>The names set without their new name (<see cref="LegacyConfigUse.OldOnly"/>), in <see cref="All"/> order.</summary>
    public static IReadOnlyList<LegacyConfigName> Unrenamed(IConfiguration configuration) =>
        [.. All.Where(name => Classify(configuration, name) == LegacyConfigUse.OldOnly)];

    /// <summary>
    /// Called once at startup. Logs one error line naming every old name set without its new one, and returns
    /// <c>false</c> (the API must not start); logs one warning per old name that is ignored because its new name is set.
    /// Values are never logged.
    /// </summary>
    public static bool CheckAtStartup(IConfiguration configuration, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(logger);
        foreach (var name in All.Where(name => Classify(configuration, name) == LegacyConfigUse.OldIgnored))
        {
            LogOldIgnored(logger, name.OldKey, name.NewKey);
        }

        var unrenamed = Unrenamed(configuration);
        if (unrenamed.Count == 0)
        {
            return true;
        }

        LogUnrenamed(logger, string.Join("; ", unrenamed.Select(name => name.Rename)), RemovedIn);
        return false;
    }

    /// <summary>The refusal as plain text (the same words as the error log line), for stderr; <c>null</c> when the API
    /// may start.</summary>
    public static string? RefusalMessage(IConfiguration configuration)
    {
        var unrenamed = Unrenamed(configuration);
        return unrenamed.Count == 0
            ? null
            : $"The API won't start: config names no longer read since {RemovedIn} are set without their Tevrin names. Rename them: {string.Join("; ", unrenamed.Select(name => name.Rename))}";
    }

    private static string? NonEmpty(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

    [LoggerMessage(Level = LogLevel.Error, Message = "The API won't start: config names no longer read since {RemovedIn} are set without their Tevrin names. Rename them: {Renames}")]
    private static partial void LogUnrenamed(ILogger logger, string renames, string removedIn);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Config name {OldName} is ignored because {NewName} is set; remove the old name")]
    private static partial void LogOldIgnored(ILogger logger, string oldName, string newName);
}
