using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Tevrin.Domain.Execution;
using Tevrin.Infrastructure;
using Tevrin.Infrastructure.Git;

namespace Tevrin.UnitTests.RepoTools;

/// <summary>
/// FR-630, FR-632, FR-633, §4.137: step checkouts with the real git CLI in a temporary workspace root: edits stay out of the
/// project's working copy, a checkpoint brings them back, and a step joins its branch once, as one commit, or not at all.
/// </summary>
public sealed class StepCheckoutTests : IDisposable
{
    private const string Branch = "tevrin/demo";

    private readonly string _workspaces = Path.Combine(Path.GetTempPath(), "tevrin-steps-tests", Guid.NewGuid().ToString("N")[..12]);
    private readonly ServiceProvider _services;
    private readonly IGitCli _git;
    private readonly IWorkingCopies _workingCopies;
    private readonly IStepCheckouts _steps;
    private readonly Guid _project = Guid.CreateVersion7();
    private readonly Guid _step = Guid.CreateVersion7();

    public StepCheckoutTests()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Workspaces:Root"] = _workspaces })
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddTevrinInfrastructure(configuration);
        _services = services.BuildServiceProvider();
        _git = _services.GetRequiredService<IGitCli>();
        _workingCopies = _services.GetRequiredService<IWorkingCopies>();
        _steps = _services.GetRequiredService<IStepCheckouts>();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Root => _workingCopies.PathFor(_project);

    public void Dispose()
    {
        _services.Dispose();
        try
        {
            foreach (var file in Directory.EnumerateFiles(_workspaces, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(_workspaces, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private async Task<string> GitAsync(string directory, params string[] arguments)
    {
        var result = await _git.RunAsync(directory, arguments, Ct);
        Assert.True(result.Succeeded, $"git {string.Join(' ', arguments)}: {result.StandardError}");
        return result.StandardOutput.Trim();
    }

    private static void Write(string root, string relative, string content)
    {
        var path = Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static string Read(string root, string relative) => File.ReadAllText(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));

    /// <summary>A repository on the project branch with one commit; returns its SHA.</summary>
    private async Task<string> RepositoryAsync()
    {
        await _workingCopies.InitAsync(_project, "main", Ct);
        await _workingCopies.CheckoutBranchAsync(_project, "main", Branch, Ct);
        Write(Root, "a.txt", "1\n2\n3\n4\n5\n6\n7\n8\n9\n");
        Write(Root, "gone.txt", "bye\n");
        Write(Root, ".gitignore", "dist/\n");
        return await CommitOnBranchAsync("initial");
    }

    private async Task<string> CommitOnBranchAsync(string message)
    {
        await GitAsync(Root, "add", "-A");
        await GitAsync(Root, "commit", "-q", "--no-verify", "-m", message);
        return await GitAsync(Root, "rev-parse", "HEAD");
    }

    private static StepCommitMessage Message(Guid step) => CodeGeneration.CommitMessage(4, "Invoice endpoint", ["a.txt"], step);

    [Fact]
    public async Task FR630_a_step_works_in_its_own_checkout_and_the_working_copy_stays_as_it_was()
    {
        var head = await RepositoryAsync();

        var checkout = await _steps.OpenAsync(_project, _step, head, Ct);
        Write(checkout.Path, "a.txt", "changed\n");
        Write(checkout.Path, "dist/new.js", "ignored by git, written by the step\n");
        File.Delete(Path.Combine(checkout.Path, "gone.txt"));
        var checkpoint = await _steps.CheckpointAsync(_project, _step, ["a.txt", "dist/new.js", "gone.txt"], Ct);
        var changes = await _steps.ListChangesAsync(_project, _step, head, Ct);

        Assert.Equal((head, false), (checkout.BaseCommit, checkout.Reused));
        Assert.Equal(
            [
                new StepFileChange("a.txt", StepFileChangeKind.Modified, "changed\n"),
                new StepFileChange("dist/new.js", StepFileChangeKind.Added, "ignored by git, written by the step\n"),
                new StepFileChange("gone.txt", StepFileChangeKind.Deleted, null),
            ],
            changes);
        Assert.Equal(checkpoint, await GitAsync(Root, "rev-parse", IStepCheckouts.CheckpointRef(_step)));
        Assert.Equal(head, await GitAsync(Root, "rev-parse", $"refs/heads/{Branch}"));
        Assert.Equal(string.Empty, await GitAsync(Root, "status", "--porcelain"));
        Assert.Equal("bye\n", Read(Root, "gone.txt"));
    }

    [Fact]
    public async Task FR630_a_file_git_would_normalise_is_no_change_unless_the_step_edits_it()
    {
        await RepositoryAsync();
        await GitAsync(Root, "config", "core.autocrlf", "false");
        Write(Root, "App.sln", "one\r\ntwo\r\n");
        Write(Root, "Lib.sln", "one\r\ntwo\r\n");
        await CommitOnBranchAsync("windows files");
        Write(Root, ".gitattributes", "*.sln text eol=crlf\n");
        await GitAsync(Root, "add", ".gitattributes");
        await GitAsync(Root, "commit", "-q", "--no-verify", "-m", "attributes");
        var head = await GitAsync(Root, "rev-parse", "HEAD");
        var checkout = await _steps.OpenAsync(_project, _step, head, Ct);
        File.SetLastWriteTimeUtc(Path.Combine(checkout.Path, "App.sln"), new DateTime(2031, 1, 1, 0, 0, 0, DateTimeKind.Utc)); // git must read it again
        Assert.Contains("App.sln", await GitAsync(checkout.Path, "status", "--porcelain"), StringComparison.Ordinal);

        Write(checkout.Path, "a.txt", "mine\n");
        await _steps.CheckpointAsync(_project, _step, ["a.txt"], Ct);

        Assert.Equal(["a.txt"], (await _steps.ListChangesAsync(_project, _step, head, Ct)).Select(c => c.Path));
        await _steps.RemoveLeftoversAsync(Ct);
        var restored = (await _steps.RestoreAsync(_project, _step, Ct))!;
        File.SetLastWriteTimeUtc(Path.Combine(restored.Path, "App.sln"), new DateTime(2032, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        Write(restored.Path, "Lib.sln", "one\r\nthree\r\n");
        await _steps.CheckpointAsync(_project, _step, ["Lib.sln"], Ct);
        Assert.Equal(["Lib.sln", "a.txt"], (await _steps.ListChangesAsync(_project, _step, head, Ct)).Select(c => c.Path));
    }

    [Fact]
    public async Task FR630_a_file_created_and_deleted_again_is_no_change()
    {
        var head = await RepositoryAsync();
        var checkout = await _steps.OpenAsync(_project, _step, head, Ct);
        Write(checkout.Path, "tmp.txt", "x");
        Assert.NotNull(await _steps.CheckpointAsync(_project, _step, ["tmp.txt"], Ct));
        File.Delete(Path.Combine(checkout.Path, "tmp.txt"));

        Assert.Null(await _steps.CheckpointAsync(_project, _step, ["tmp.txt", "never.txt"], Ct));
    }

    [Fact]
    public async Task FR632_an_open_checkout_is_reused_and_a_lost_one_restored_from_its_checkpoint()
    {
        var head = await RepositoryAsync();
        var checkout = await _steps.OpenAsync(_project, _step, head, Ct);
        Write(checkout.Path, "a.txt", "saved\n");
        File.Delete(Path.Combine(checkout.Path, "gone.txt"));
        var checkpoint = await _steps.CheckpointAsync(_project, _step, ["a.txt", "gone.txt"], Ct);
        Write(checkout.Path, "half.txt", "not saved");

        var reused = await _steps.OpenAsync(_project, _step, head, Ct);
        Assert.True(reused.Reused);
        Assert.True(File.Exists(Path.Combine(reused.Path, "half.txt")));

        // A new process: the checkouts go, the checkpoint stays.
        Assert.Equal(1, await _steps.RemoveLeftoversAsync(Ct));
        Assert.False(Directory.Exists(checkout.Path));
        Assert.DoesNotContain(_step.ToString("N"), await GitAsync(Root, "worktree", "list"), StringComparison.Ordinal);

        // The branch moved on since; the step still goes on from where it started.
        Write(Root, "other.txt", "x\n");
        await CommitOnBranchAsync("another step");
        var restored = await _steps.RestoreAsync(_project, _step, Ct);

        Assert.Equal(head, restored!.BaseCommit);
        Assert.Equal("saved\n", Read(restored.Path, "a.txt"));
        Assert.False(File.Exists(Path.Combine(restored.Path, "gone.txt")));
        Assert.False(File.Exists(Path.Combine(restored.Path, "half.txt")));
        Assert.Equal(checkpoint, await _steps.CheckpointAsync(_project, _step, [], Ct)); // nothing new to save
        Assert.Equal(["a.txt", "gone.txt"], (await _steps.ListChangesAsync(_project, _step, head, Ct)).Select(c => c.Path));
    }

    [Fact]
    public async Task FR632_a_checkpoint_names_a_run_only_when_it_was_saved_after_the_run_ended()
    {
        var head = await RepositoryAsync();
        var checkout = await _steps.OpenAsync(_project, _step, head, Ct);
        var run = Guid.CreateVersion7();
        Write(checkout.Path, "a.txt", "first turn\n");
        var during = await _steps.CheckpointAsync(_project, _step, ["a.txt"], Ct);
        Assert.Null((await _steps.RestoreAsync(_project, _step, Ct))!.FinishedRun);

        // The end of the run changed nothing more, but says that nothing is missing.
        var atEnd = await _steps.CheckpointAsync(_project, _step, ["a.txt"], Ct, run);

        Assert.NotEqual(during, atEnd);
        Assert.Equal(run, (await _steps.RestoreAsync(_project, _step, Ct))!.FinishedRun);
        Assert.Equal(atEnd, await _steps.CheckpointAsync(_project, _step, [], Ct, run));

        // A later run's first turn: the checkpoint is no longer that of a finished run.
        Write(checkout.Path, "a.txt", "next run\n");
        await _steps.CheckpointAsync(_project, _step, ["a.txt"], Ct);
        Assert.Null((await _steps.RestoreAsync(_project, _step, Ct))!.FinishedRun);
    }

    [Fact]
    public async Task FR637_a_preview_shows_the_change_on_the_newest_commit_and_changes_nothing()
    {
        var head = await RepositoryAsync();
        var checkout = await _steps.OpenAsync(_project, _step, head, Ct);
        Write(checkout.Path, "new.txt", "mine\n");
        File.Delete(Path.Combine(checkout.Path, "gone.txt"));
        var checkpoint = (await _steps.CheckpointAsync(_project, _step, ["new.txt", "gone.txt"], Ct))!;
        Write(Root, "other.txt", "x\n");
        var newest = await CommitOnBranchAsync("another step");

        var preview = await _steps.PreviewJoinAsync(_project, Branch, checkpoint, Ct);

        Assert.Equal(newest, preview.Head);
        Assert.Equal(
            [new StepFileChange("gone.txt", StepFileChangeKind.Deleted, null), new StepFileChange("new.txt", StepFileChangeKind.Added, "mine\n")],
            preview.Changes!);
        Assert.Equal(newest, await GitAsync(Root, "rev-parse", $"refs/heads/{Branch}"));
        Assert.Equal(string.Empty, await GitAsync(Root, "status", "--porcelain"));

        // Checked against an older commit: the branch has moved, so it isn't joined.
        Assert.Equal(StepJoinStatus.BranchMoved, (await _steps.JoinAsync(_project, Branch, _step, checkpoint, Message(_step), Ct, head)).Status);
        Assert.Equal(StepJoinStatus.Joined, (await _steps.JoinAsync(_project, Branch, _step, checkpoint, Message(_step), Ct, newest)).Status);
        Assert.Empty((await _steps.PreviewJoinAsync(_project, Branch, checkpoint, Ct)).Changes!);
    }

    [Fact]
    public async Task FR637_a_guard_runs_inside_the_lock_and_decides_whether_the_step_joins()
    {
        var head = await RepositoryAsync();
        var checkout = await _steps.OpenAsync(_project, _step, head, Ct);
        Write(checkout.Path, "a.txt", "mine\n");
        var checkpoint = (await _steps.CheckpointAsync(_project, _step, ["a.txt"], Ct))!;
        var refused = new StepJoinResult(StepJoinStatus.BranchMoved, null, []);
        var open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var first = _steps.JoinAsync(_project, Branch, _step, checkpoint, Message(_step), Ct, guard: async _ =>
        {
            entered.SetResult();
            await open.Task;
            return refused;
        });
        await entered.Task;
        var guarded = false;
        var second = _steps.JoinAsync(_project, Branch, _step, checkpoint, Message(_step), Ct, guard: join =>
        {
            guarded = true;
            return join();
        });

        Assert.False(guarded); // it waits for the lock before its guard runs
        open.SetResult();
        Assert.Same(refused, await first);
        Assert.Equal(StepJoinStatus.Joined, (await second).Status);
        Assert.True(guarded);
    }

    [Fact]
    public void FR636_the_free_space_of_the_workspace_disk_is_read_before_the_folder_exists() =>
        Assert.True(_services.GetRequiredService<IWorkspaceDisk>().FreeBytes() > 0);

    [Fact]
    public async Task FR637_a_preview_of_a_change_that_does_not_fit_names_the_files()
    {
        var head = await RepositoryAsync();
        var checkout = await _steps.OpenAsync(_project, _step, head, Ct);
        Write(checkout.Path, "a.txt", "mine\n");
        var checkpoint = (await _steps.CheckpointAsync(_project, _step, ["a.txt"], Ct))!;
        Write(Root, "a.txt", "theirs\n");
        await CommitOnBranchAsync("another step");

        var preview = await _steps.PreviewJoinAsync(_project, Branch, checkpoint, Ct);

        Assert.Null(preview.Changes);
        Assert.Equal(["a.txt"], preview.Conflicts);
    }

    [Fact]
    public async Task FR633_without_edits_there_is_no_checkpoint_and_a_dropped_step_starts_clean()
    {
        var head = await RepositoryAsync();
        var checkout = await _steps.OpenAsync(_project, _step, head, Ct);
        Assert.Null(await _steps.CheckpointAsync(_project, _step, [], Ct));
        Assert.Null(await _steps.RestoreAsync(_project, _step, Ct));

        Write(checkout.Path, "a.txt", "rejected\n");
        Assert.NotNull(await _steps.CheckpointAsync(_project, _step, ["a.txt"], Ct));
        await _steps.DropAsync(_project, _step, Ct);
        await _steps.DropAsync(_project, _step, Ct); // dropping twice is fine

        Assert.False(Directory.Exists(checkout.Path));
        Assert.Null(await _workingCopies.ResolveCommitAsync(_project, IStepCheckouts.CheckpointRef(_step), Ct));
        var clean = await _steps.OpenAsync(_project, _step, head, Ct);
        Assert.False(clean.Reused);
        Assert.StartsWith("1\n", Read(clean.Path, "a.txt"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR633_opening_at_another_commit_moves_the_checkout_without_its_edits()
    {
        var head = await RepositoryAsync();
        var checkout = await _steps.OpenAsync(_project, _step, head, Ct);
        Write(checkout.Path, "junk.txt", "x");
        Write(Root, "other.txt", "x\n");
        var next = await CommitOnBranchAsync("another step");

        var moved = await _steps.OpenAsync(_project, _step, next, Ct);

        Assert.Equal((next, false), (moved.BaseCommit, moved.Reused));
        Assert.True(File.Exists(Path.Combine(moved.Path, "other.txt")));
        Assert.False(File.Exists(Path.Combine(moved.Path, "junk.txt")));
    }

    [Fact]
    public async Task FR637_two_steps_join_one_after_the_other_as_one_commit_each_and_only_once()
    {
        var head = await RepositoryAsync();
        var otherStep = Guid.CreateVersion7();
        var first = await _steps.OpenAsync(_project, _step, head, Ct);
        var second = await _steps.OpenAsync(_project, otherStep, head, Ct);
        Write(first.Path, "a.txt", "one\n2\n3\n4\n5\n6\n7\n8\n9\n");
        File.Delete(Path.Combine(first.Path, "gone.txt"));
        Write(second.Path, "a.txt", "1\n2\n3\n4\n5\n6\n7\n8\nnine\n");
        var firstCheckpoint = (await _steps.CheckpointAsync(_project, _step, ["a.txt", "gone.txt"], Ct))!;
        var secondCheckpoint = (await _steps.CheckpointAsync(_project, otherStep, ["a.txt"], Ct))!;

        var a = await _steps.JoinAsync(_project, Branch, _step, firstCheckpoint, Message(_step), Ct);
        var b = await _steps.JoinAsync(_project, Branch, otherStep, secondCheckpoint, Message(otherStep), Ct);
        var again = await _steps.JoinAsync(_project, Branch, _step, firstCheckpoint, Message(_step), Ct);

        Assert.Equal((StepJoinStatus.Joined, StepJoinStatus.Joined), (a.Status, b.Status));
        Assert.Equal((StepJoinStatus.AlreadyJoined, a.Commit!.Sha), (again.Status, again.Commit!.Sha));
        Assert.Equal("a.txt", Assert.Single(a.Commit.Files).Path); // the deleted file has no content
        Assert.Equal("2", await GitAsync(Root, "rev-list", "--count", $"{head}..refs/heads/{Branch}"));
        Assert.Equal(b.Commit!.Sha, await GitAsync(Root, "rev-parse", "HEAD"));
        Assert.Equal("one\n2\n3\n4\n5\n6\n7\n8\nnine\n", Read(Root, "a.txt"));
        Assert.False(File.Exists(Path.Combine(Root, "gone.txt")));
        Assert.Equal(string.Empty, await GitAsync(Root, "status", "--porcelain"));
        Assert.Equal(a.Commit.Sha, (await _workingCopies.FindStepCommitAsync(_project, Branch, _step, Ct))!.Sha);
        Assert.Contains($"Tevrin-Step-Id: {_step:D}", await GitAsync(Root, "log", "-1", "--format=%(trailers)", a.Commit.Sha), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR637_a_change_that_conflicts_or_lost_its_base_does_not_apply_and_changes_nothing()
    {
        var head = await RepositoryAsync();
        var checkout = await _steps.OpenAsync(_project, _step, head, Ct);
        Write(checkout.Path, "a.txt", "mine\n");
        var checkpoint = (await _steps.CheckpointAsync(_project, _step, ["a.txt"], Ct))!;
        Write(Root, "a.txt", "theirs\n");
        var next = await CommitOnBranchAsync("another step");

        var conflict = await _steps.JoinAsync(_project, Branch, _step, checkpoint, Message(_step), Ct);

        Assert.Equal((StepJoinStatus.DoesNotApply, null), (conflict.Status, conflict.Commit));
        Assert.Equal(["a.txt"], conflict.Conflicts);
        Assert.Equal(next, await GitAsync(Root, "rev-parse", $"refs/heads/{Branch}"));
        Assert.Equal("theirs\n", Read(Root, "a.txt"));
        Assert.Equal(string.Empty, await GitAsync(Root, "status", "--porcelain"));

        // Rolled back past the step's base commit.
        await GitAsync(Root, "reset", "--hard", "-q", "main");
        var lost = await _steps.JoinAsync(_project, Branch, _step, checkpoint, Message(_step), Ct);
        Assert.Equal(StepJoinStatus.DoesNotApply, lost.Status);
        Assert.Equal(await GitAsync(Root, "rev-parse", "main"), await GitAsync(Root, "rev-parse", $"refs/heads/{Branch}"));
    }

    [Fact]
    public async Task FR630_no_hook_runs_and_the_checkpoint_is_never_pushed()
    {
        var head = await RepositoryAsync();
        var hooks = Path.Combine(Root, ".git", "hooks");
        Directory.CreateDirectory(hooks);
        foreach (var hook in new[] { "pre-commit", "commit-msg", "post-checkout", "post-commit", "reference-transaction" })
        {
            var file = Path.Combine(hooks, hook);
            File.WriteAllText(file, "#!/bin/sh\necho ran >> \"$(git rev-parse --git-common-dir)/hook-ran\"\n");
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(file, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }

        var remotePath = Path.Combine(_workspaces, "remote.git");
        Directory.CreateDirectory(remotePath);
        await GitAsync(remotePath, "init", "-q", "--bare");
        await GitAsync(Root, "remote", "add", "origin", remotePath);
        var checkout = await _steps.OpenAsync(_project, _step, head, Ct);
        Write(checkout.Path, "a.txt", "x\n");
        var checkpoint = (await _steps.CheckpointAsync(_project, _step, ["a.txt"], Ct))!;

        await _steps.JoinAsync(_project, Branch, _step, checkpoint, Message(_step), Ct);
        var pushed = await _workingCopies.PushBranchAsync(_project, Branch, new GitRemote(remotePath, new Dictionary<string, string>(), []), Ct);

        Assert.True(pushed.Succeeded, pushed.StandardError);
        Assert.Equal($"refs/heads/{Branch}", await GitAsync(remotePath, "for-each-ref", "--format=%(refname)"));
        Assert.False(File.Exists(Path.Combine(Root, ".git", "hook-ran")));
    }

    [Fact]
    public async Task FR630_a_tracked_link_the_step_changes_becomes_an_ordinary_file()
    {
        await RepositoryAsync();
        Write(Root, "target.txt", "a.txt");
        var blob = await GitAsync(Root, "hash-object", "-w", "target.txt");
        File.Delete(Path.Combine(Root, "target.txt"));
        await GitAsync(Root, "update-index", "--add", "--cacheinfo", $"120000,{blob},link");
        await GitAsync(Root, "commit", "-q", "--no-verify", "-m", "link");
        var head = await GitAsync(Root, "rev-parse", "HEAD");

        var checkout = await _steps.OpenAsync(_project, _step, head, Ct);
        Write(checkout.Path, "link", "../../../../etc/passwd");
        var checkpoint = (await _steps.CheckpointAsync(_project, _step, ["link"], Ct))!;

        Assert.StartsWith("100644 ", await GitAsync(Root, "ls-tree", checkpoint, "link"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task FR637_the_lock_is_free_while_steps_work_and_deleting_the_project_removes_their_checkouts()
    {
        var head = await RepositoryAsync();
        var ids = Enumerable.Range(0, 3).Select(_ => Guid.CreateVersion7()).ToList();

        var checkouts = await Task.WhenAll(ids.Select(id => _steps.OpenAsync(_project, id, head, Ct)));
        Assert.NotNull(await _workingCopies.ResolveCommitAsync(_project, head, Ct)); // checkouts are open, the lock isn't held

        Assert.Equal(3, checkouts.Select(c => c.Path).Distinct().Count());
        Assert.True(_services.GetRequiredService<IWorkspaceStore>().TryDelete(_project));
        Assert.All(checkouts, c => Assert.False(Directory.Exists(c.Path)));
    }

    [Fact]
    public async Task FR632_leftovers_of_a_deleted_project_are_removed_too()
    {
        var orphan = Path.Combine(_workspaces, ".steps", Guid.CreateVersion7().ToString("N"), Guid.CreateVersion7().ToString("N"));
        Write(orphan, "a.txt", "x");

        Assert.Equal(1, await _steps.RemoveLeftoversAsync(Ct));

        Assert.False(Directory.Exists(Path.GetDirectoryName(orphan)));
        Assert.Equal(0, await _steps.RemoveLeftoversAsync(Ct));
    }
}
