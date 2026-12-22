using System.Text;
using System.Text.Json;
using Tevrin.Domain.RepoTools;
using Tevrin.Engine.Runtime.Llm;
using Tevrin.Infrastructure.RepoTools;

namespace Tevrin.UnitTests.RepoTools;

/// <summary>
/// FR-629, FR-630, FR-631: the session's newer tools over a directory: outline and lookups, edits only on declared files,
/// the result suffix, concurrent reads and the log of edits.
/// </summary>
public sealed class RepoToolEditSessionTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "tevrin-repotools-tests", Guid.NewGuid().ToString("N"));

    public RepoToolEditSessionTests()
    {
        Write("README.md", "# Demo\n");
        Write("src/app.ts", "export const a = 1;\nexport const b = 1;\n");
        Write("src/old/gone.ts", "bye\n");
        Write(".tevrin/rules.md", "humans only\n");
        Write(".git", "gitdir: /somewhere\n");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private string Full(string relative) => Path.Combine(_root, relative.Replace('/', Path.DirectorySeparatorChar));

    private void Write(string relative, string content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Full(relative))!);
        File.WriteAllText(Full(relative), content);
    }

    private static LlmToolCall Call(string tool, object args, string id = "c1") => new(id, tool, JsonSerializer.Serialize(args));

    private RepoToolSession Session(RepoToolBudget? budget = null, Func<int, int, string?>? suffix = null, params string[] declared) =>
        new(_root, budget: budget, options: new RepoToolSessionOptions
        {
            Edits = new RepoEditScope(declared),
            SpecSection = s => s == "FR-3" ? "FR-3 in full" : null,
            PlanStep = s => $"step {s}",
            ResultSuffix = suffix,
        });

    [Theory]
    [InlineData("\uFEFFone\r\ntwo\r\n", "a\nb\n", "\uFEFFa\r\nb\r\n")]
    [InlineData("one\ntwo\n", "a\r\nb\r\n", "a\nb\n")]
    [InlineData("one\r\ntwo\r\nthree\n", "a\nb\n", "a\r\nb\r\n")]
    [InlineData("one", "a\r\nb\n", "a\r\nb\n")]
    public async Task FR630_write_file_keeps_the_line_endings_and_byte_order_mark_of_the_file_it_replaces(string before, string content, string after)
    {
        await File.WriteAllBytesAsync(Full("src/app.ts"), new UTF8Encoding(false).GetBytes(before), Ct);

        await Session(declared: ["src/app.ts"]).ExecuteAsync(Call("write_file", new { path = "src/app.ts", content }), Ct);

        Assert.Equal(new UTF8Encoding(false).GetBytes(after), await File.ReadAllBytesAsync(Full("src/app.ts"), Ct));
    }

    [Fact]
    public async Task FR630_a_declared_file_is_created_edited_and_deleted()
    {
        var session = Session(declared: ["src/new/b.ts", "src/app.ts", "src/old/gone.ts"]);

        var created = await session.ExecuteAsync(Call("write_file", new { path = "src/new/b.ts", content = "one\ntwo\n" }), Ct);
        var edited = await session.ExecuteAsync(Call("edit_file", new { path = "src/app.ts", oldText = "b = 1", newText = "b = 2" }), Ct);
        var deleted = await session.ExecuteAsync(Call("delete_file", new { path = "src/old/gone.ts" }), Ct);

        Assert.Equal("Created src/new/b.ts (2 lines).\n", created.Content);
        Assert.Equal("one\ntwo\n", File.ReadAllText(Full("src/new/b.ts")));
        Assert.False(edited.IsError, edited.Content);
        Assert.Equal("export const a = 1;\nexport const b = 2;\n", File.ReadAllText(Full("src/app.ts")));
        Assert.False(deleted.IsError, deleted.Content);
        Assert.False(Directory.Exists(Full("src/old"))); // Git keeps no empty directory
        Assert.Equal(3, session.ChangeCount);
        Assert.Equal(["src/app.ts", "src/new/b.ts", "src/old/gone.ts"], session.ChangedPaths);
    }

    [Fact]
    public async Task FR630_writing_the_same_text_changes_nothing()
    {
        var session = Session(declared: ["README.md"]);

        var result = await session.ExecuteAsync(Call("write_file", new { path = "README.md", content = "# Demo\n" }), Ct);

        Assert.False(result.IsError);
        Assert.Contains("nothing changed", result.Content, StringComparison.Ordinal);
        Assert.Equal(0, session.ChangeCount);
        Assert.Equal(1, session.SuccessfulEdits);
    }

    [Fact]
    public async Task FR630_a_passage_found_twice_is_refused_and_the_file_unchanged()
    {
        var session = Session(declared: ["src/app.ts"]);
        var before = File.ReadAllBytes(Full("src/app.ts"));

        var result = await session.ExecuteAsync(Call("edit_file", new { path = "src/app.ts", oldText = "= 1;", newText = "= 2;" }), Ct);

        Assert.True(result.IsError);
        Assert.StartsWith("PASSAGE_NOT_UNIQUE:", result.Content, StringComparison.Ordinal);
        Assert.Contains("occurs 2 times", result.Content, StringComparison.Ordinal);
        Assert.Equal(before, File.ReadAllBytes(Full("src/app.ts")));
        Assert.Equal(0, session.ChangeCount);
        Assert.Equal(0, session.SuccessfulEdits);
    }

    [Theory]
    [InlineData("README.md", "NOT_DECLARED")]
    [InlineData(".tevrin/rules.md", "PROTECTED_PATH")]
    [InlineData(".git", "UNSAFE_PATH")]
    [InlineData("../outside.txt", "UNSAFE_PATH")]
    public async Task FR630_an_undeclared_or_protected_file_is_refused_with_a_reason_and_unchanged(string path, string code)
    {
        // Declared or not makes no difference to the protected ones.
        var session = Session(declared: ["src/app.ts", ".tevrin/rules.md", ".git", "../outside.txt"]);
        var before = File.Exists(Full(path)) ? File.ReadAllText(Full(path)) : null;

        LlmToolResult[] results =
        [
            await session.ExecuteAsync(Call("write_file", new { path, content = "x" }), Ct),
            await session.ExecuteAsync(Call("edit_file", new { path, oldText = "e", newText = "x" }), Ct),
            await session.ExecuteAsync(Call("delete_file", new { path }), Ct),
        ];

        Assert.All(results, r => Assert.StartsWith(code + ":", r.Content, StringComparison.Ordinal));
        Assert.All(results, r => Assert.Contains("Nothing was changed", r.Content, StringComparison.Ordinal));
        Assert.Equal(before, File.Exists(Full(path)) ? File.ReadAllText(Full(path)) : null);
    }

    [Fact]
    public async Task FR630_a_session_without_an_edit_scope_refuses_every_edit()
    {
        var session = new RepoToolSession(_root);

        var result = await session.ExecuteAsync(Call("write_file", new { path = "README.md", content = "x" }), Ct);

        Assert.StartsWith("NOT_DECLARED:", result.Content, StringComparison.Ordinal);
        Assert.Equal("# Demo\n", File.ReadAllText(Full("README.md")));
    }

    [Fact]
    public async Task FR630_a_link_is_never_written_through()
    {
        var outside = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "tevrin-repotools-tests", "outside-" + Guid.NewGuid().ToString("N"))).FullName;
        File.WriteAllText(Path.Combine(outside, "keep.txt"), "outside");
        var link = Full("linked");
        if (OperatingSystem.IsWindows())
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, outside]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
            await process.WaitForExitAsync(Ct);
        }
        else
        {
            Directory.CreateSymbolicLink(link, outside);
        }

        var session = Session(declared: ["linked/keep.txt", "linked/new.txt"]);

        var write = await session.ExecuteAsync(Call("write_file", new { path = "linked/new.txt", content = "x" }), Ct);
        var delete = await session.ExecuteAsync(Call("delete_file", new { path = "linked/keep.txt" }), Ct);

        Assert.StartsWith("UNSAFE_PATH:", write.Content, StringComparison.Ordinal);
        Assert.StartsWith("UNSAFE_PATH:", delete.Content, StringComparison.Ordinal);
        Assert.Equal(["keep.txt"], Directory.GetFiles(outside).Select(Path.GetFileName));
        Directory.Delete(link);
        Directory.Delete(outside, recursive: true);
    }

    [Fact]
    public async Task FR630_a_file_that_is_not_utf8_text_is_not_edited()
    {
        File.WriteAllBytes(Full("latin.txt"), [0x63, 0x61, 0x66, 0xE9, 0x0A]);
        var session = Session(declared: ["latin.txt"]);

        var result = await session.ExecuteAsync(Call("edit_file", new { path = "latin.txt", oldText = "caf", newText = "x" }), Ct);

        Assert.StartsWith("INVALID_ARGUMENT:", result.Content, StringComparison.Ordinal);
        Assert.Equal([0x63, 0x61, 0x66, 0xE9, 0x0A], File.ReadAllBytes(Full("latin.txt")));
    }

    [Fact]
    public async Task FR630_NFRSEC2_edits_are_logged_without_their_text_and_a_marker_is_never_written()
    {
        var token = "ghp" + "_" + new string('a', 36);
        Write("settings.txt", $"TOKEN={token}\n");
        var session = Session(declared: ["settings.txt", "src/app.ts"]);

        await session.ExecuteAsync(Call("write_file", new { path = "src/app.ts", content = "very private text" }), Ct);
        var copied = await session.ExecuteAsync(Call("edit_file", new { path = "settings.txt", oldText = "TOKEN=[REDACTED:github_token]", newText = "KEY=[REDACTED:github_token]" }), Ct);
        await session.ExecuteAsync(new LlmToolCall("c", "write_file", "broken very private text"), Ct);

        Assert.StartsWith("REDACTED_TEXT:", copied.Content, StringComparison.Ordinal);
        Assert.Equal($"TOKEN={token}\n", File.ReadAllText(Full("settings.txt")));
        var log = session.ToJson();
        Assert.DoesNotContain("private text", log, StringComparison.Ordinal);
        Assert.DoesNotContain("REDACTED:", log, StringComparison.Ordinal);
        Assert.Contains("""{"path":"src/app.ts","contentBytes":17}""", log, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR629_outline_file_lists_declarations_with_secrets_redacted()
    {
        var session = Session();

        var outline = await session.ExecuteAsync(Call("outline_file", new { path = "src/app.ts" }), Ct);
        var hidden = await session.ExecuteAsync(Call("outline_file", new { path = ".tevrin/rules.md" }), Ct);

        Assert.Equal("src/app.ts (2 declarations in 2 lines)\n1: export const a = 1;\n2: export const b = 1;\n", outline.Content);
        Assert.StartsWith("NOT_FOUND:", hidden.Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR629_the_spec_and_the_plan_are_read_through_the_given_lookups()
    {
        var session = Session();

        Assert.Equal("FR-3 in full", (await session.ExecuteAsync(Call("read_spec_section", new { section = "FR-3" }), Ct)).Content);
        Assert.Equal("step 4", (await session.ExecuteAsync(Call("read_plan_step", new { step = 4 }), Ct)).Content);
        Assert.StartsWith("NOT_FOUND:", (await session.ExecuteAsync(Call("read_spec_section", new { section = "FR-9" }), Ct)).Content, StringComparison.Ordinal);
        Assert.StartsWith("NOT_FOUND:", (await new RepoToolSession(_root).ExecuteAsync(Call("read_plan_step", new { step = 1 }), Ct)).Content, StringComparison.Ordinal);
    }

    [Fact]
    public void FR629_FR630_the_tool_sets_have_a_fixed_order()
    {
        Assert.Equal(["list_files", "read_file", "search_code", "outline_file"], RepoToolDefinitions.ReadOnly.Select(d => d.Name));
        Assert.Equal([.. RepoToolNames.Reads, .. RepoToolNames.Edits], RepoToolDefinitions.Execution.Select(d => d.Name));
        Assert.Same(RepoToolDefinitions.Execution, Session().Definitions);
        Assert.Same(RepoToolDefinitions.All, new RepoToolSession(_root).Definitions);
        Assert.All(RepoToolDefinitions.Execution, d => Assert.Equal("object", d.InputSchema.GetProperty("type").GetString()));
    }

    [Fact]
    public async Task FR631_every_result_ends_with_the_callers_suffix_and_the_limits_are_the_callers()
    {
        var session = Session(new RepoToolBudget(2, 10_000), (used, allowed) => $"[{allowed - used} of {allowed} calls left]");

        var first = await session.ExecuteAsync(Call("read_file", new { path = "README.md" }), Ct);
        var second = await session.ExecuteAsync(Call("read_file", new { path = "nope" }), Ct);
        var third = await session.ExecuteAsync(Call("read_file", new { path = "README.md" }), Ct);

        Assert.EndsWith("# Demo\n[1 of 2 calls left]", first.Content, StringComparison.Ordinal);
        Assert.EndsWith("\n[0 of 2 calls left]", second.Content, StringComparison.Ordinal);
        Assert.StartsWith("TOOL_LIMIT:", third.Content, StringComparison.Ordinal);
        Assert.EndsWith("\n[0 of 2 calls left]", third.Content, StringComparison.Ordinal);
        Assert.Equal((true, false), (session.LimitReached, session.ByteLimitReached));
        Assert.Equal(Encoding.UTF8.GetByteCount("README.md (lines 1-1 of 1)\n# Demo\n"), session.Budget.BytesUsed);
    }

    [Fact]
    public async Task FR631_the_byte_limit_is_told_apart()
    {
        var session = Session(new RepoToolBudget(10, 5));

        await session.ExecuteAsync(Call("read_file", new { path = "README.md" }), Ct);
        await session.ExecuteAsync(Call("read_file", new { path = "README.md" }), Ct);

        Assert.Equal((true, true), (session.LimitReached, session.ByteLimitReached));
    }

    [Fact]
    public async Task FR629_reads_run_together_and_keep_their_order_in_the_count_and_the_log()
    {
        const int n = 40;
        for (var i = 0; i < n; i++)
        {
            Write($"many/{i}.txt", new string('x', 100));
        }

        var session = Session(new RepoToolBudget(n, 1_000_000), (used, _) => $"#{used}");
        var calls = Enumerable.Range(0, n).Select(i => Call("read_file", new { path = $"many/{i}.txt" }, $"c{i}")).ToList();
        Assert.All(calls, c => Assert.True(session.CanRunConcurrently(c)));

        var results = await Task.WhenAll(calls.Select(c => session.ExecuteAsync(c, Ct)));

        for (var i = 0; i < n; i++)
        {
            Assert.Equal($"c{i}", results[i].CallId);
            Assert.EndsWith($"#{i + 1}", results[i].Content, StringComparison.Ordinal);
            Assert.Equal($"many/{i}.txt", session.Calls[i].Arguments!["path"]!.GetValue<string>());
        }

        Assert.Equal(session.Budget.BytesUsed, session.Calls.Sum(c => c.Bytes));
        Assert.Equal(n, session.Budget.CallsUsed);
    }

    [Fact]
    public async Task FR629_calls_from_many_threads_never_pass_the_limits()
    {
        var session = Session(new RepoToolBudget(50, 1000));

        var results = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ => Task.Run(() => session.ExecuteAsync(Call("read_file", new { path = "README.md" }), Ct), Ct)));

        Assert.Equal(100, session.Calls.Count);
        Assert.True(session.Budget.CallsUsed <= 50);
        Assert.Equal(1000, session.Budget.BytesUsed);
        Assert.Equal(1000, session.Calls.Sum(c => c.Bytes));
        Assert.Contains(results, r => r.Content.StartsWith("TOOL_LIMIT:", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("search_code", true)]
    [InlineData("read_plan_step", true)]
    [InlineData("write_file", false)]
    [InlineData("edit_file", false)]
    [InlineData("delete_file", false)]
    [InlineData("run_shell", false)]
    public void FR629_only_reads_may_run_together(string tool, bool expected)
    {
        Assert.Equal(expected, Session().CanRunConcurrently(new LlmToolCall("c", tool, "{}")));
    }
}
