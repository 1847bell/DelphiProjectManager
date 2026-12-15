namespace DelphiBuilder;

internal sealed partial class WorkspaceGit
{
    public async Task DiscardAsync(string? branch, IReadOnlyList<GitChange> confirmed, bool all)
    {
        await EnsureReadyAsync(branch);
        var changes = await ReadChangesAsync();
        if (all ? !changes.Files.SequenceEqual(confirmed) : !changes.Files.Contains(confirmed[0]))
            throw new InvalidOperationException("未提交文件列表已变化，请重新确认放弃范围。");
        if (confirmed.Any(change => change.Submodule))
            throw new InvalidOperationException("变更涉及子模块，请先在子模块中处理。");

        var tracked = new HashSet<string>(StringComparer.Ordinal);
        var untracked = new List<string>();
        foreach (var change in confirmed)
        {
            if (change.Untracked) untracked.Add(change.Path);
            else
            {
                tracked.Add(change.Path);
                if (change.Index == 'R' && change.OriginalPath is { } original) tracked.Add(original);
            }
        }
        // A file replaced by a directory can contain ignored or unrelated files.
        foreach (var path in tracked.Concat(untracked))
            if (Directory.Exists(WorktreeFilePath(path)))
                throw new InvalidOperationException($"路径为目录，请先在别处处理：{path}");
        foreach (var change in confirmed)
        {
            if (change.Index == 'R' && change.OriginalPath is { } original && !untracked.Contains(original) && WorktreeFileExists(original))
                throw new InvalidOperationException($"重命名前的路径已有文件，请先处理：{original}");
            if (change.Index == 'D' && change.Worktree != '?' && WorktreeFileExists(change.Path))
                throw new InvalidOperationException($"原路径已有文件，请先处理：{change.Path}");
        }

        if (tracked.Count > 0)
        {
            var head = await RunAsync(["rev-parse", "--verify", "--quiet", "HEAD^{commit}"]);
            var arguments = head.ExitCode == 1
                ? new[] { "--literal-pathspecs", "rm", "--force", "--pathspec-from-file=-", "--pathspec-file-nul" }
                : ["--literal-pathspecs", "restore", "--source=" + head.Output.TrimEnd('\r', '\n'), "--staged", "--worktree",
                    "--no-recurse-submodules", "--ignore-skip-worktree-bits", "--pathspec-from-file=-", "--pathspec-file-nul"];
            if (head.ExitCode != 1) head.Check();
            (await RunAsync(arguments, string.Join('\0', tracked) + '\0')).Check();
        }
        foreach (var path in untracked)
            // A rename's old name can also appear as untracked. Restore just recreated it from HEAD.
            if (!tracked.Contains(path)) File.Delete(WorktreeFilePath(path));
    }

    private bool WorktreeFileExists(string path)
    {
        var fullPath = WorktreeFilePath(path);
        return File.Exists(fullPath) || new FileInfo(fullPath).LinkTarget is not null;
    }

    private string WorktreeFilePath(string path)
    {
        var localPath = Path.GetFullPath(path, RootPath);
        var relative = Path.GetRelativePath(RootPath, localPath);
        if (relative == "." || relative == ".." || relative.StartsWith("..\\", StringComparison.Ordinal) || Path.IsPathRooted(relative))
            throw new InvalidOperationException($"路径不在仓库内：{path}");
        for (var parent = Path.GetDirectoryName(localPath); parent is not null &&
            !parent.Equals(Path.TrimEndingDirectorySeparator(RootPath), StringComparison.OrdinalIgnoreCase); parent = Path.GetDirectoryName(parent))
            if (Directory.Exists(parent) && (File.GetAttributes(parent) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidOperationException($"路径经过目录链接，请在别处处理：{path}");
        return localPath;
    }
}
