namespace Tevrin.ConsumerApi.Configuration;

/// <summary>FR-489: the start-up refusal line, <see cref="ConsumerConfigurationProblem.LogLine"/> as a structured log entry.</summary>
public static partial class ConsumerStartupLog
{
    /// <summary>The logger category of the refusal.</summary>
    public const string Category = "Tevrin.ConsumerApi.Configuration";

    [LoggerMessage(Level = LogLevel.Error, Message = "The consumer API won't start: {Setting} {Reason}")]
    public static partial void Refused(ILogger logger, string setting, string reason);
}
