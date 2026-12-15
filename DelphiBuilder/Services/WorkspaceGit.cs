using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text;

namespace DelphiBuilder;

internal enum GitAction { FastForward, Switch, Commit, Push, Merge, Rebase }

internal sealed record GitBranch(string Name, string Upstream, string Remote, string RemoteRef, string Distance, bool CanUpdate)
{
    public string Ref => "refs/heads/" + Name;
    public bool CanPush => Remote.Length > 0 && Remote != "." && RemoteRef.StartsWith("refs/heads/", StringComparison.Ordinal);
}

internal sealed record GitChange(string Path, string? OriginalPath, char Index, char Worktree,
    string HeadBlob, string IndexBlob, string HeadMode, string IndexMode, string WorktreeMode, bool DirtySubmodule)
{
    public bool Untracked => Index == '?';
    public bool Unmerged => Index == 'U' || Worktree == 'U' || (Index, Worktree) is ('A', 'A') or ('D', 'D');
    public bool Submodule => HeadMode == "160000" || IndexMode == "160000" || WorktreeMode == "160000";
}

internal readonly record struct GitChanges(IReadOnlyList<GitChange> Files)
{
    public int Count => Files.Count;
    public bool Unmerged => Files.Any(file => file.Unmerged);
    public bool DirtySubmodules => Files.Any(file => file.DirtySubmodule);
}

internal sealed partial class WorkspaceGit(string root, string? hooksPath = null)
{
    private const string MergeConflict = "合并将出现冲突，请在别处进行此操作";
    private const string RestoreConflict = "恢复将出现冲突，请在别处进行此操作";
    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    public string RootPath => root;

    public static async Task<WorkspaceGit?> OpenAsync(string directory)
    {
        var result = await new WorkspaceGit(directory).RunAsync(["rev-parse", "--show-toplevel"]);
        if (result.ExitCode == 0) return new WorkspaceGit(result.Output.TrimEnd('\r', '\n'));
        if (result.Error.StartsWith("fatal: not a git repository", StringComparison.Ordinal) ||
            result.Error.StartsWith("fatal: this operation must be run in a work tree", StringComparison.Ordinal)) return null;
        throw result.Failure();
    }

    public async Task<GitBranch[]> ReadBranchesAsync()
    {
        var output = await OutputAsync("for-each-ref",
            "--format=%(refname:lstrip=2)%09%(upstream)%09%(upstream:remotename)%09%(upstream:remoteref)%09%(upstream:track,nobracket)", "refs/heads/");
        return output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line =>
        {
            var fields = line.TrimEnd('\r').Split('\t');
            var tracking = fields[4];
            return new GitBranch(fields[0], fields[1], fields[2], fields[3], FormatDistance(tracking),
                fields[1].Length > 0 && tracking != "gone");
        }).ToArray();
    }

    private static string FormatDistance(string tracking)
    {
        var ahead = "";
        var behind = "";
        foreach (var field in tracking.Split(", "))
        {
            if (field.StartsWith("ahead ", StringComparison.Ordinal)) ahead = "↑" + field[6..];
            if (field.StartsWith("behind ", StringComparison.Ordinal)) behind = "↓" + field[7..];
        }
        return behind.Length > 0 && ahead.Length > 0 ? $"{behind} {ahead}" : behind + ahead;
    }

    public async Task<string?> ReadHeadAsync()
    {
        var result = await RunAsync(["symbolic-ref", "--quiet", "HEAD"]);
        if (result.ExitCode == 1) return null;
        result.Check();
        return result.Output.TrimEnd('\r', '\n')["refs/heads/".Length..];
    }

    public async Task<GitChanges> ReadChangesAsync() => ParseChanges(await OutputAsync("status", "--porcelain=v2", "-z",
        "--untracked-files=all", "--ignore-submodules=none"));

    private static GitChanges ParseChanges(string output)
    {
        var files = new List<GitChange>();
        var stagedDeletions = new Dictionary<string, int>(StringComparer.Ordinal);
        Span<Range> fields = stackalloc Range[11];
        var records = output.AsSpan();
        while (!records.IsEmpty)
        {
            var end = records.IndexOf('\0');
            var record = records[..end];
            records = records[(end + 1)..];
            if (record[0] == '?')
            {
                var path = record[2..].ToString();
                if (stagedDeletions.TryGetValue(path, out var index))
                    files[index] = files[index] with { Worktree = '?', WorktreeMode = "100644" };
                else
                    files.Add(new GitChange(path, null, '?', '?', "", "", "000000", "000000", "100644", false));
                continue;
            }

            var unmerged = record[0] == 'u';
            var rename = record[0] == '2';
            var length = unmerged ? 11 : rename ? 10 : 9;
            record.Split(fields[..length], ' ');
            string? originalPath = null;
            if (rename)
            {
                var originalEnd = records.IndexOf('\0');
                originalPath = records[..originalEnd].ToString();
                records = records[(originalEnd + 1)..];
            }

            var pathName = record[fields[length - 1]].ToString();
            if (!unmerged && record[2] == 'D') stagedDeletions.Add(pathName, files.Count);
            files.Add(new GitChange(pathName, originalPath, record[2], record[3],
                record[fields[unmerged ? 8 : 6]].ToString(), unmerged ? "" : record[fields[7]].ToString(),
                record[fields[unmerged ? 4 : 3]].ToString(), unmerged ? "000000" : record[fields[4]].ToString(),
                record[fields[unmerged ? 6 : 5]].ToString(), record[5] == 'S' && (record[7] != '.' || record[8] != '.')));
        }
        return new GitChanges(files);
    }

    public static bool ChangesTree(GitAction action) => action is GitAction.FastForward or GitAction.Switch or GitAction.Merge or GitAction.Rebase;

    public Task FetchAsync() => CheckAsync("fetch", "--all", "--no-recurse-submodules");

    public async Task CommitAsync(string branch, string message)
    {
        await EnsureReadyAsync(branch);
        var changes = await ReadChangesAsync();
        CheckPendingChanges(changes);
        await CheckAsync("add", "--all");
        (await RunAsync(["-c", "i18n.commitEncoding=UTF-8", "commit", "--cleanup=verbatim", "--file=-"], message)).Check();
    }

    public async Task ExecuteAsync(GitAction action, GitBranch branch, string? current, bool stash)
    {
        await EnsureReadyAsync(current);
        string? target = action switch
        {
            GitAction.Switch => branch.Ref,
            GitAction.FastForward or GitAction.Merge or GitAction.Rebase when branch.Name == current => branch.Upstream,
            GitAction.Merge or GitAction.Rebase => branch.Ref,
            _ => null
        };
        if (target == "") throw new InvalidOperationException("所选分支没有可用的上游。");
        if (action == GitAction.Push && !branch.CanPush)
            throw new InvalidOperationException($"分支 {branch.Name} 没有配置可推送的远端上游。");

        if (stash) await ExecuteWithStashAsync(action, branch, current, target);
        else await ApplyActionAsync(action, branch, target);
    }

    private async Task EnsureReadyAsync(string? expectedBranch)
    {
        if (await ReadHeadAsync() != expectedBranch)
            throw new InvalidOperationException("当前分支已变化，请重新选择 Git 操作。");
        var gitDir = await OutputAsync("rev-parse", "--absolute-git-dir");
        if (new[] { "MERGE_HEAD", "CHERRY_PICK_HEAD", "REVERT_HEAD", "BISECT_START" }.Any(name => File.Exists(Path.Combine(gitDir, name))) ||
            new[] { "rebase-merge", "rebase-apply", "sequencer" }.Any(name => Directory.Exists(Path.Combine(gitDir, name))) ||
            await HasConflictsAsync())
            throw new InvalidOperationException("仓库有未完成的 Git 操作或未解决的冲突，请先在别处处理。");
    }

    private static void CheckPendingChanges(GitChanges changes)
    {
        if (changes.Unmerged) throw new InvalidOperationException("仍有未解决的 Git 冲突，请先在别处处理。");
        if (changes.DirtySubmodules) throw new InvalidOperationException("子模块内有未提交文件，请先在子模块中处理。");
    }

    private async Task ApplyActionAsync(GitAction action, GitBranch branch, string? target, bool trial = false)
    {
        var arguments = action switch
        {
            GitAction.Switch when trial => new[] { "switch", "--detach", "--no-overwrite-ignore", "--", target! },
            GitAction.Switch => ["switch", "--no-guess", "--no-recurse-submodules", "--no-overwrite-ignore", "--", branch.Name],
            GitAction.FastForward => ["merge", "--ff-only", "--no-autostash", "--no-overwrite-ignore", "--", target!],
            GitAction.Merge => ["-c", "rerere.enabled=false", "merge", "--ff", "--commit", "--no-squash", "--no-edit", "--no-autostash", "--no-overwrite-ignore", "--", target!],
            GitAction.Rebase => ["-c", "rerere.enabled=false", "rebase", "--no-update-refs", "--no-autostash", "--no-fork-point", "--", target!],
            GitAction.Push => ["push", "--recurse-submodules=no", "--", branch.Remote, $"{branch.Ref}:{branch.RemoteRef}"],
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };
        var result = await RunAsync(arguments);
        if (result.ExitCode == 0) return;
        if (action is GitAction.Merge or GitAction.Rebase)
        {
            var failure = result.Failure(await HasConflictsAsync() ? MergeConflict : null);
            if (!trial) await AbortIntegrationAsync(action, failure);
            throw failure;
        }
        throw result.Failure();
    }

    private async Task AbortIntegrationAsync(GitAction action, Exception failure)
    {
        var gitDir = await OutputAsync("rev-parse", "--absolute-git-dir");
        var merging = action == GitAction.Merge && File.Exists(Path.Combine(gitDir, "MERGE_HEAD"));
        var rebasing = action == GitAction.Rebase && (Directory.Exists(Path.Combine(gitDir, "rebase-merge")) || Directory.Exists(Path.Combine(gitDir, "rebase-apply")));
        if (!merging && !rebasing) return;
        var abort = await RunAsync([merging ? "merge" : "rebase", "--abort"]);
        if (abort.ExitCode != 0) throw abort.Failure(failure.Message + "\nGit 无法中止本次操作。");
    }

    private async Task ExecuteWithStashAsync(GitAction action, GitBranch branch, string? current, string? target)
    {
        var changes = await ReadChangesAsync();
        CheckPendingChanges(changes);
        if (changes.Count == 0)
        {
            await ApplyActionAsync(action, branch, target);
            return;
        }

        var head = await ResolveCommitAsync("HEAD");
        var destination = target is null ? null : await ResolveCommitAsync(target);
        var marker = $"DelphiBuilder {Guid.NewGuid():N}";
        var saved = await RunAsync(["stash", "push", "--include-untracked", "--message", marker]);
        var stash = await FindStashAsync(marker);
        if (saved.ExitCode != 0)
            throw saved.Failure(stash is null ? null : $"贮藏已保留（{stash.Value.Id}）。");
        if (stash is null) throw new InvalidOperationException("Git 未创建本次贮藏，操作已停止。");

        Exception? failure = null;
        try
        {
            if ((await ReadChangesAsync()).Count != 0)
                throw new InvalidOperationException("贮藏后仍有未提交文件，操作已停止。");
            if (destination is not null)
            {
                await CheckStashRestoreAsync(action, branch, head, destination, stash.Value.Id);
                if (await ReadHeadAsync() != current || await ResolveCommitAsync("HEAD") != head || await ResolveCommitAsync(target!) != destination)
                    throw new InvalidOperationException("试跑期间分支已变化，操作已停止。");
            }
            await EnsureReadyAsync(current);
            await ApplyActionAsync(action, branch, target);
        }
        catch (Exception exception) { failure = exception; }

        try
        {
            if (failure is not null && (await ReadHeadAsync() != current || await ResolveCommitAsync("HEAD") != head))
                throw new InvalidOperationException("原分支已变化，无法自动恢复贮藏。");
            await ApplyStashAsync(stash.Value.Id);
            if (await FindStashAsync(marker) is { } entry && entry.Id == stash.Value.Id)
                await CheckAsync("stash", "drop", entry.Selector);
        }
        catch (Exception exception)
        {
            var message = failure is null ? exception.Message : $"{failure.Message}\n{exception.Message}";
            throw new InvalidOperationException($"{message}\n贮藏已保留（{stash.Value.Id}）。", exception);
        }
        if (failure is not null) ExceptionDispatchInfo.Throw(failure);
    }

    private async Task CheckStashRestoreAsync(GitAction action, GitBranch branch, string head, string target, string stash)
    {
        var directory = Directory.CreateTempSubdirectory("DelphiBuilderGit-");
        var path = Path.Combine(directory.FullName, "worktree");
        var trialHooks = Path.Combine(directory.FullName, "hooks");
        try
        {
            await CheckAsync("-c", $"core.hooksPath={trialHooks}", "worktree", "add", "--detach", "--quiet", "--", path, head);
            var trial = new WorkspaceGit(path, trialHooks);
            try
            {
                await trial.ApplyActionAsync(action, branch, target, trial: true);
                await trial.ApplyStashAsync(stash);
            }
            finally { await CheckAsync("worktree", "remove", "--force", "--", path); }
        }
        finally { if (!Directory.Exists(path)) directory.Delete(); }
    }

    private async Task ApplyStashAsync(string stash)
    {
        var result = await RunAsync(["-c", "rerere.enabled=false", "stash", "apply", "--index", stash]);
        if (result.ExitCode == 0) return;
        var conflict = result.Error.Contains("conflicts in index", StringComparison.Ordinal) ||
            result.Error.Contains("already exists, no checkout", StringComparison.Ordinal) || await HasConflictsAsync();
        throw result.Failure(conflict ? RestoreConflict : null);
    }

    private async Task<(string Id, string Selector)?> FindStashAsync(string marker)
    {
        var output = await OutputAsync("stash", "list", "--format=%H%x09%gd%x09%gs");
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!line.TrimEnd('\r').EndsWith(": " + marker, StringComparison.Ordinal)) continue;
            var fields = line.Split('\t', 3);
            return (fields[0], fields[1]);
        }
        return null;
    }

    private async Task<bool> HasConflictsAsync() => (await OutputAsync("ls-files", "--unmerged", "-z")).Length != 0;
    private Task<string> ResolveCommitAsync(string reference) => OutputAsync("rev-parse", "--verify", reference + "^{commit}");
    private async Task CheckAsync(params string[] args) => (await RunAsync(args)).Check();

    private async Task<string> OutputAsync(params string[] args)
    {
        var result = await RunAsync(args);
        result.Check();
        return result.Output.TrimEnd('\r', '\n');
    }

    private async Task<GitResult> RunAsync(string[] args, string? input = null)
    {
        using var process = StartGit(args, input is not null);
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        if (input is not null)
        {
            await process.StandardInput.WriteAsync(input);
            process.StandardInput.Close();
        }
        await process.WaitForExitAsync();
        return new GitResult(process.ExitCode, await output, await error);
    }

    private Process StartGit(string[] args, bool redirectInput)
    {
        var start = new ProcessStartInfo("git.exe")
        {
            WorkingDirectory = root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = redirectInput,
            StandardOutputEncoding = Utf8, StandardErrorEncoding = Utf8
        };
        if (redirectInput) start.StandardInputEncoding = Utf8;
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
        start.Environment["GIT_EDITOR"] = "true";
        start.Environment["LC_ALL"] = "C";
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("submodule.recurse=false");
        if (hooksPath is not null)
        {
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add($"core.hooksPath={hooksPath}");
        }
        foreach (var argument in args) start.ArgumentList.Add(argument);
        return Process.Start(start)!;
    }

    private readonly record struct GitResult(int ExitCode, string Output, string Error)
    {
        public void Check() { if (ExitCode != 0) throw Failure(); }

        public Exception Failure(string? prefix = null)
        {
            var details = string.Join('\n', new[] { Output.Trim(), Error.Trim() }.Where(text => text.Length > 0));
            return new InvalidOperationException($"{prefix}{(prefix is null ? "" : "\n")}Git 操作失败（{ExitCode}）\n{details}");
        }
    }
}
