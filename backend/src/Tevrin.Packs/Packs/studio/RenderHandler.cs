using Tevrin.Engine.Domain.Pipelines;

namespace Tevrin.Packs.Studio;

/// <summary>
/// FR-405: <c>studio.render</c>, the engine adapter of <see cref="ProductionPackRenderer"/>. It reads the run's chosen
/// <c>package</c> (the promoted variant), <c>script</c>, <c>research_notes</c> and <c>content_brief</c>, the pinned
/// <c>channel_profile</c> (for the words per minute) and the fact-checker's warnings, and completes with the
/// <c>production_pack</c> Markdown as its output. It publishes nothing.
/// </summary>
public sealed class RenderHandler(IStudioInputsSource inputs) : IStageHandler
{
    private static readonly string[] Required =
        [StudioArtifacts.Package, StudioArtifacts.Script, StudioArtifacts.ResearchNotes, StudioArtifacts.ContentBrief];

    public async Task<StageHandlerResult> ExecuteAsync(StageHandlerContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var read = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var key in Required.Append(StudioArtifacts.ChannelProfile))
        {
            read[key] = await inputs.ReadArtifactAsync(context.RunId, key, cancellationToken).ConfigureAwait(false);
        }

        if (Required.FirstOrDefault(k => read[k] is null) is { } missing)
        {
            return Failed($"studio.render: the run has no {missing}.");
        }

        var warnings = await inputs.ReadFactCheckWarningsAsync(context.RunId, cancellationToken).ConfigureAwait(false);
        try
        {
            return new StageHandlerResult(StageHandlerOutcome.Completed)
            {
                Output = ProductionPackRenderer.Render(new ProductionInputs(
                    Package.Read(read[StudioArtifacts.Package]),
                    Script.Read(read[StudioArtifacts.Script]),
                    ResearchNotes.Read(read[StudioArtifacts.ResearchNotes]),
                    ContentBrief.Read(read[StudioArtifacts.ContentBrief]),
                    read[StudioArtifacts.ChannelProfile] is { } channel ? ChannelProfile.Read(channel) : ChannelProfile.Default,
                    warnings)),
            };
        }
        catch (FormatException e)
        {
            return Failed("studio.render: " + e.Message);
        }
    }

    private static StageHandlerResult Failed(string message) => new(StageHandlerOutcome.Failed, message);
}
