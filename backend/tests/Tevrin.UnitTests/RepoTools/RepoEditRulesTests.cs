using Tevrin.Domain.RepoTools;

namespace Tevrin.UnitTests.RepoTools;

/// <summary>FR-630: which files a step may change, the arguments of the edit tools and the exact, unique replacement (pure rules).</summary>
public class RepoEditRulesTests
{
    // Built at run time so the source holds no secret-shaped literal.
    private static readonly string Token = "ghp" + "_" + new string('a', 36);
    private static readonly string KeyHeader = "-----BEGIN " + "PRIVATE KEY-----";
    private static readonly string KeyFooter = "-----END " + "PRIVATE KEY-----";

    private static string? Code(Tevrin.Engine.Domain.Common.Result result) => result.Error?.Code;

    [Theory]
    [InlineData("src/a.ts", null)]
    [InlineData("src/A.ts", RepoToolErrors.NotDeclared)]
    [InlineData("src/b.ts", RepoToolErrors.NotDeclared)]
    [InlineData(".tevrin/rules.md", RepoToolErrors.ProtectedPath)]
    [InlineData(".aide/rules.md", RepoToolErrors.ProtectedPath)]
    [InlineData(".git/config", RepoToolErrors.UnsafePath)]
    [InlineData("db/0001.sql", RepoToolErrors.ProtectedPath)]
    [InlineData("package-lock.json", null)]
    public void FR630_only_declared_files_may_change_and_never_the_protected_ones(string path, string? code)
    {
        var scope = new RepoEditScope(
            ["./src/a.ts", ".tevrin/rules.md", ".aide/rules.md", ".git/config", "db/0001.sql", "package-lock.json"],
            p => p == "db/0001.sql" ? "it is an applied migration." : null);

        Assert.Equal(code, scope.Check(path)?.Code);
    }

    [Fact]
    public void FR630_edit_arguments_are_checked()
    {
        Assert.Equal(new EditFileArguments("a.ts", "x", ""), RepoToolArguments.ParseEditFile("""{"path":"./a.ts","old_text":"x","new_text":""}""").Value);
        Assert.Equal(new WriteFileArguments("a.ts", ""), RepoToolArguments.ParseWriteFile("""{"path":"a.ts","content":""}""").Value);
        Assert.Equal(RepoToolErrors.InvalidArgument, Code(RepoToolArguments.ParseEditFile("""{"path":"a.ts","oldText":"","newText":"y"}""")));
        Assert.Equal(RepoToolErrors.InvalidArgument, Code(RepoToolArguments.ParseEditFile("""{"path":"a.ts","oldText":"x"}""")));
        Assert.Equal(RepoToolErrors.InvalidArgument, Code(RepoToolArguments.ParseEditFile("""{"path":"a.ts","oldText":"x","newText":"x"}""")));
        Assert.Equal(RepoToolErrors.InvalidArgument, Code(RepoToolArguments.ParseWriteFile("""{"path":"a.ts"}""")));
        Assert.Equal(RepoToolErrors.InvalidArgument, Code(RepoToolArguments.ParseWriteFile("""{"path":"a.ts","content":"\ud800"}""")));
        Assert.Equal(RepoToolErrors.InvalidArgument, Code(RepoToolArguments.ParseDeleteFile("{}")));
        var unsafePath = RepoToolArguments.ParseDeleteFile("""{"path":"../x"}""");
        Assert.Equal(RepoToolErrors.UnsafePath, Code(unsafePath));
        Assert.Contains("Nothing was changed", unsafePath.Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR629_lookup_arguments_are_checked()
    {
        Assert.Equal("FR-3", RepoToolArguments.ParseSpecSection("""{"section":" FR-3 "}""").Value);
        Assert.Equal("4", RepoToolArguments.ParsePlanStep("""{"step":4}""").Value);
        Assert.Equal("4", RepoToolArguments.ParsePlanStep("""{"step":"4"}""").Value);
        Assert.Equal(RepoToolErrors.InvalidArgument, Code(RepoToolArguments.ParsePlanStep("""{"step":0}""")));
        Assert.Equal(RepoToolErrors.InvalidArgument, Code(RepoToolArguments.ParseSpecSection("""{"section":""}""")));
    }

    [Fact]
    public void FR630_a_unique_passage_is_replaced()
    {
        Assert.Equal("a\nB\nB2\nc\n", RepoEdits.Replace("a\nb\nc\n", "b\n", "B\nB2\n").Value);
        Assert.Equal("a\n", RepoEdits.Replace("a\nb\n", "b\n", "").Value);
        Assert.Equal("[REDACTED:x] b", RepoEdits.Replace("[REDACTED:x] a", "[REDACTED:x] a", "[REDACTED:x] b").Value); // the file's own text
    }

    [Theory]
    [InlineData("x\ny\nx\n", "x", 2)]
    [InlineData("aaa", "aa", 2)]
    [InlineData("x x x", "x", 3)]
    public void FR630_a_passage_found_more_than_once_is_refused_naming_the_count(string content, string passage, int count)
    {
        var result = RepoEdits.Replace(content, passage, "z");

        Assert.Equal(RepoToolErrors.PassageNotUnique, Code(result));
        Assert.Contains($"occurs {count} times", result.Error!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void FR630_a_passage_that_is_not_there_is_refused()
    {
        Assert.Equal(RepoToolErrors.PassageNotFound, Code(RepoEdits.Replace("a\n", "A", "b")));
    }

    [Theory]
    [InlineData("a\r\nb\r\nc\r\n", "a\nb", "x\ny", "x\r\ny\r\nc\r\n")]
    [InlineData("a\r\nb\nc\r\n", "b\n", "x\ny\n", "a\r\nx\ny\nc\r\n")]
    [InlineData("a\r\nb", "b", "b\nc", "a\r\nb\r\nc")]
    public void FR630_line_endings_are_kept(string content, string passage, string replacement, string expected)
    {
        Assert.Equal(expected, RepoEdits.Replace(content, passage, replacement).Value);
    }

    [Fact]
    public void FR630_NFRSEC2_an_edit_never_writes_the_marker_or_uncovers_a_secret()
    {
        var file = $"A=1\nTOKEN={Token}\nB=2\n";
        const string shown = "TOKEN=[REDACTED:github_token]";

        // Copying the shown line back would replace the secret by its marker.
        Assert.Equal(RepoToolErrors.RedactedText, Code(RepoEdits.Replace(file, shown, "TOKEN2=[REDACTED:github_token]")));
        Assert.Equal(RepoToolErrors.RedactedText, Code(RepoEdits.Replace(file, "A=1", "A=[REDACTED:github_token]")));

        // Changing part of the line, or joining text to it, could stop the pattern from matching.
        Assert.Equal(RepoToolErrors.RedactedText, Code(RepoEdits.Replace(file, "TOKEN=", "TOKEN_")));
        Assert.Equal(RepoToolErrors.RedactedText, Code(RepoEdits.Replace($"x\n{Token}\n", "x\n", "x")));

        // The secret itself reads as absent, whether or not the guess is right.
        Assert.Equal(RepoToolErrors.PassageNotFound, Code(RepoEdits.Replace(file, Token[..10], "x")));

        // Other lines can be edited, and the whole line can be replaced to remove the secret.
        Assert.Equal($"A=1\nTOKEN={Token}\nB=3\n", RepoEdits.Replace(file, "B=2", "B=3").Value);
        Assert.Equal("A=1\nTOKEN=env\nB=2\n", RepoEdits.Replace(file, shown, "TOKEN=env").Value);
    }

    [Fact]
    public void FR630_NFRSEC2_a_private_key_is_removed_whole_or_not_at_all()
    {
        var file = $"{KeyHeader}\nMIIabc\n{KeyFooter}\nend\n";
        const string marker = "[REDACTED:private_key]";

        Assert.Equal(RepoToolErrors.RedactedText, Code(RepoEdits.Replace("top\n" + file, "top\n" + marker, "top\nx")));
        Assert.Equal("end\n", RepoEdits.Replace(file, $"{marker}\n{marker}\n{marker}\nend", "end").Value);
    }

    [Fact]
    public void FR630_new_content_must_be_text_of_a_sane_size_without_new_markers()
    {
        Assert.Null(RepoEdits.CheckContent("hello", null));
        Assert.Null(RepoEdits.CheckContent("[REDACTED:x]", "docs say [REDACTED:x]"));
        Assert.Equal(RepoToolErrors.RedactedText, RepoEdits.CheckContent("k=[REDACTED:github_token]", $"k={Token}")?.Code);
        Assert.Equal(RepoToolErrors.InvalidArgument, RepoEdits.CheckContent("a\0b", null)?.Code);
        Assert.Equal(RepoToolErrors.FileTooLarge, RepoEdits.CheckContent(new string('x', RepoToolLimits.MaxEditableFileBytes + 1), null)?.Code);
    }
}
