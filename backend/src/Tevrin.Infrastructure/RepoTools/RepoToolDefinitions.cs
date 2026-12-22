using System.Text.Json;
using Tevrin.Domain.RepoTools;
using Tevrin.Engine.Runtime.Llm;

namespace Tevrin.Infrastructure.RepoTools;

/// <summary>The definitions of the repo tools sent to the model (FR-71, FR-629, FR-630). The sets are in a fixed order, so the
/// tools part of a prompt is the same for every run (§4.134).</summary>
public static class RepoToolDefinitions
{
    public static LlmToolDefinition ListFiles { get; } = new(
        RepoToolNames.ListFiles,
        $"List files and directories of the project repository (read-only). Directories end with '/'. Paths are relative to the repository root ('.' is the root). Depth 1-{RepoToolLimits.MaxListDepth}, at most {RepoToolLimits.MaxListEntries} entries.",
        Schema($$"""
            {"type":"object","properties":{
              "path":{"type":"string","description":"Directory relative to the repository root, e.g. '.' or 'src'."},
              "depth":{"type":"integer","minimum":1,"maximum":{{RepoToolLimits.MaxListDepth}},"description":"How many levels to list (default {{RepoToolLimits.DefaultListDepth}})."}
            },"required":["path"],"additionalProperties":false}
            """));

    public static LlmToolDefinition ReadFile { get; } = new(
        RepoToolNames.ReadFile,
        $"Read a text file of the project repository (read-only), optionally a line range (1-based, inclusive). Returns {RepoToolLimits.DefaultReadLines} lines unless endLine asks for more, at most {RepoToolLimits.MaxReadLines} lines or {RepoToolLimits.MaxReadBytes / 1024} KB per call; the header gives the range, the file's total lines and whether the result was truncated. Secrets are redacted.",
        Schema($$"""
            {"type":"object","properties":{
              "path":{"type":"string","description":"File path relative to the repository root."},
              "startLine":{"type":"integer","minimum":1,"description":"First line (default 1)."},
              "endLine":{"type":"integer","minimum":1,"description":"Last line (default: {{RepoToolLimits.DefaultReadLines}} lines from startLine)."}
            },"required":["path"],"additionalProperties":false}
            """));

    public static LlmToolDefinition SearchCode { get; } = new(
        RepoToolNames.SearchCode,
        $"Search the text files of the project repository (read-only) for a plain-text query (case-insensitive) or a regular expression. Returns up to {RepoToolLimits.MaxSearchMatches} matches, grouped by file as 'line: text'.",
        Schema("""
            {"type":"object","properties":{
              "query":{"type":"string","description":"Text to find, or a .NET regular expression when regex is true."},
              "pathGlob":{"type":"string","description":"Only files matching this glob, e.g. 'src/**/*.cs' or '*.md'."},
              "regex":{"type":"boolean","description":"Treat query as a regular expression (default false)."}
            },"required":["query"],"additionalProperties":false}
            """));

    public static LlmToolDefinition OutlineFile { get; } = new(
        RepoToolNames.OutlineFile,
        "List the top-level declarations of a text file of the project repository (types and their members, functions, exports, tables, headings) with their line numbers, without its code. Use it to find the range to read in a long file.",
        Schema("""
            {"type":"object","properties":{
              "path":{"type":"string","description":"File path relative to the repository root."}
            },"required":["path"],"additionalProperties":false}
            """));

    public static LlmToolDefinition ReadSpecSection { get; } = new(
        RepoToolNames.ReadSpecSection,
        "Read a part of the specification in full: a section by its heading, or a requirement by its id, as listed in the specification index.",
        Schema("""
            {"type":"object","properties":{
              "section":{"type":"string","description":"A heading or requirement id from the index, e.g. 'Data model' or 'FR-3'."}
            },"required":["section"],"additionalProperties":false}
            """));

    public static LlmToolDefinition ReadPlanStep { get; } = new(
        RepoToolNames.ReadPlanStep,
        "Read another step of the plan in full, by its number in the plan outline.",
        Schema("""
            {"type":"object","properties":{
              "step":{"type":"integer","minimum":1,"description":"The step number."}
            },"required":["step"],"additionalProperties":false}
            """));

    public static LlmToolDefinition WriteFile { get; } = new(
        RepoToolNames.WriteFile,
        $"Create a file, or replace all of an existing one. Give the complete text, never a part or a placeholder. Only files this step declares; at most {RepoToolLimits.MaxEditableFileBytes / 1024} KB. For a small change to an existing file use edit_file.",
        Schema("""
            {"type":"object","properties":{
              "path":{"type":"string","description":"A file this step declares, relative to the repository root."},
              "content":{"type":"string","description":"The complete text of the file."}
            },"required":["path","content"],"additionalProperties":false}
            """));

    public static LlmToolDefinition EditFile { get; } = new(
        RepoToolNames.EditFile,
        "Replace one passage of a file this step declares. oldText must match the file exactly, whitespace included and without line numbers, and occur exactly once; otherwise nothing changes and the result says how often it occurs. Include enough surrounding lines to make it unique.",
        Schema("""
            {"type":"object","properties":{
              "path":{"type":"string","description":"A file this step declares, relative to the repository root."},
              "oldText":{"type":"string","description":"The exact passage to replace."},
              "newText":{"type":"string","description":"The text to put in its place; empty removes the passage."}
            },"required":["path","oldText","newText"],"additionalProperties":false}
            """));

    public static LlmToolDefinition DeleteFile { get; } = new(
        RepoToolNames.DeleteFile,
        "Delete a file this step declares.",
        Schema("""
            {"type":"object","properties":{
              "path":{"type":"string","description":"A file this step declares, relative to the repository root."}
            },"required":["path"],"additionalProperties":false}
            """));

    /// <summary>The three tools the SDLC agents offer today (FR-71).</summary>
    public static IReadOnlyList<LlmToolDefinition> All { get; } = [ListFiles, ReadFile, SearchCode];

    /// <summary>FR-629: the read tools over a repository.</summary>
    public static IReadOnlyList<LlmToolDefinition> ReadOnly { get; } = [ListFiles, ReadFile, SearchCode, OutlineFile];

    /// <summary>FR-629, FR-630: the tools of an execution step: every read, then the edits.</summary>
    public static IReadOnlyList<LlmToolDefinition> Execution { get; } =
        [ListFiles, ReadFile, SearchCode, OutlineFile, ReadSpecSection, ReadPlanStep, WriteFile, EditFile, DeleteFile];

    private static JsonElement Schema(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }
}
