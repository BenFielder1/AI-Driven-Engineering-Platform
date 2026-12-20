using Tevrin.Engine.Domain.Gates;

namespace Tevrin.Packs.Studio;

/// <summary>FR-400: the agent keys of <c>content-studio</c>.</summary>
public static class StudioAgents
{
    public const string TopicScout = "topic-scout";

    public const string Researcher = "researcher";

    public const string ScriptWriter = "script-writer";

    /// <summary>FR-402: the fact-checker validator agent bound on <c>write</c>.</summary>
    public const string ScriptFactChecker = "script-fact-checker";

    public const string Editor = "editor";

    public const string Packager = "packager";

    public static IReadOnlyList<string> All { get; } = [TopicScout, Researcher, ScriptWriter, ScriptFactChecker, Editor, Packager];
}

/// <summary>FR-399: the artifact keys of <c>content-studio</c>.</summary>
public static class StudioArtifacts
{
    /// <summary>Project scope, approval required, pinned at run start (FR-352).</summary>
    public const string ChannelProfile = "channel_profile";

    /// <summary>The run's input (the webhook trigger's payload): the idea and the pasted sources.</summary>
    public const string ContentBrief = "content_brief";

    public const string Topic = "topic";

    public const string ResearchNotes = "research_notes";

    public const string Script = "script";

    /// <summary>FR-403: the editor's routing output (<c>route</c>, <c>route_reason</c>, scores, notes).</summary>
    public const string EditReview = "edit_review";

    /// <summary>FR-404: the title and thumbnail package (3 variants; the chosen one is promoted).</summary>
    public const string Package = "package";

    /// <summary>For review: Markdown, approval required (FR-405).</summary>
    public const string ProductionPack = "production_pack";

    /// <summary>The JSON artifacts, each with a schema in <c>artifacts/</c>.</summary>
    public static IReadOnlyList<string> Json { get; } = [ChannelProfile, ContentBrief, Topic, ResearchNotes, Script, EditReview, Package];

    /// <summary>The Markdown artifacts (no schema).</summary>
    public static IReadOnlyList<string> Markdown { get; } = [ProductionPack];

    /// <summary>The JSON Schema file a JSON artifact names.</summary>
    public static string SchemaOf(string artifactKey) => artifactKey + ".schema.json";
}

/// <summary>FR-400, FR-404, FR-405: the studio gate keys: the publish review, the variant pick, and the engine's
/// escalation (after the rules or the fact-checker still reject the last attempt, or the revision cap is reached).</summary>
public static class StudioGates
{
    public const string PublishApproval = "publish_approval";

    public static IReadOnlyList<string> All { get; } = [PublishApproval, EngineGates.VariantSelect, EngineGates.Escalation];
}

/// <summary>FR-401, FR-402, FR-404: the studio pack's 0.9.0 and 1.0.0 guard names (namespaced by <see cref="StudioPack.PackId"/>).
/// FR-518 (1.0.0) and FR-621 (1.1.0): each is now an alias of the rule that replaced it (<see cref="StudioRules.Aliases"/>),
/// which no class implements, so runs pinned to earlier definitions still run (FR-627).</summary>
public static class StudioGuardNames
{
    /// <summary>§5.2: 0.9.0's requires-guard on <c>scout</c> (the brief's 200,000-character total); an alias of
    /// <see cref="StudioRules.BriefLimits"/>.</summary>
    public const string BriefLimits = "studio.brief-limits";

    /// <summary>FR-401, §4.89 V1: 1.0.0's veto on <c>scout</c>; an alias of <see cref="StudioRules.RepeatTopic"/> (FR-621).</summary>
    public const string RepeatTopic = "studio.repeat-topic";

    /// <summary>FR-401, §4.89 R1–R4: 1.0.0's check of <c>research_notes</c>; an alias of <see cref="StudioRules.ResearchGrounding"/>.</summary>
    public const string ResearchGrounding = "studio.research-grounding";

    /// <summary>FR-402, §4.90 S1–S6: 1.0.0's check of <c>script</c>; an alias of <see cref="StudioRules.ScriptTraceability"/>.</summary>
    public const string ScriptTraceability = "studio.script-traceability";

    /// <summary>FR-404, §4.91 P1–P3: 1.0.0's check of each <c>package</c> variant; an alias of <see cref="StudioRules.PackageRules"/>.</summary>
    public const string PackageRules = "studio.package-rules";

}

/// <summary>FR-405: the stage handler names the studio pack registers. None is external: Tevrin publishes nothing.</summary>
public static class StudioHandlerNames
{
    /// <summary>FR-405, §4.92: 1.0.0's production pack handler; an alias of <see cref="StudioRules.Render"/> (FR-621).</summary>
    public const string Render = "studio.render";
}

/// <summary>FR-402: the job types of the pack's <c>agents:</c> bindings (a binding needs a registered job type,
/// D-0.7.0-42).</summary>
public static class StudioJobTypes
{
    /// <summary>The <c>script-fact-checker</c> binding on <c>write</c>.</summary>
    public const string ScriptFactCheck = "studio.script-fact-check";

    public static IReadOnlyList<string> All { get; } = [ScriptFactCheck];
}

/// <summary>FR-398: the prompt template names the definition's agents use (one per agent, embedded as
/// <c>agents/&lt;key&gt;.md</c>, FR-623).</summary>
public static class StudioPrompts
{
    public const string TopicScout = "studio.topic-scout";

    public const string Researcher = "studio.researcher";

    public const string ScriptWriter = "studio.script-writer";

    public const string ScriptFactChecker = "studio.script-fact-checker";

    public const string Editor = "studio.editor";

    public const string Packager = "studio.packager";

    public static IReadOnlyList<string> All { get; } = [TopicScout, Researcher, ScriptWriter, ScriptFactChecker, Editor, Packager];
}
