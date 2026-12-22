namespace Tevrin.Domain.Sdlc;

/// <summary>
/// FR-317: the SDLC's agent tool names (namespaced by the pack id, FR-278), for a stage's <c>agent.tools</c>: the read-only
/// repo tools of FR-71 and FR-629 and, since 1.1.0, the edit tools of FR-630. The model sees them as <c>list_files</c>,
/// <c>read_file</c> and so on, in this order, bound in the host's DI. The definition names the first three: the execution
/// step's session decides which tools its agent is sent.
/// </summary>
public static class SdlcToolNames
{
    public const string ListFiles = "sdlc.list-files";

    public const string ReadFile = "sdlc.read-file";

    public const string SearchCode = "sdlc.search-code";

    public const string OutlineFile = "sdlc.outline-file";

    public const string ReadSpecSection = "sdlc.read-spec-section";

    public const string ReadPlanStep = "sdlc.read-plan-step";

    public const string WriteFile = "sdlc.write-file";

    public const string EditFile = "sdlc.edit-file";

    public const string DeleteFile = "sdlc.delete-file";

    /// <summary>The tools that change nothing (tier <c>read</c>).</summary>
    public static IReadOnlyList<string> Reads { get; } = [ListFiles, ReadFile, SearchCode, OutlineFile, ReadSpecSection, ReadPlanStep];

    /// <summary>FR-630: the tools that change a step's own checkout (tier <c>write</c>).</summary>
    public static IReadOnlyList<string> Edits { get; } = [WriteFile, EditFile, DeleteFile];

    /// <summary>Every SDLC tool name, in the order the model is offered them.</summary>
    public static IReadOnlyList<string> All { get; } = [.. Reads, .. Edits];
}
