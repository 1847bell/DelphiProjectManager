using System.ComponentModel;

namespace DelphiBuilder;

public sealed partial class MainForm
{
    private readonly ComboBox _gitWorkspaces = new()
    {
        Name = "GitWorkspaces", AccessibleName = "工作区", Dock = DockStyle.Fill,
        DisplayMember = nameof(WorkspaceRecord.Name), DropDownStyle = ComboBoxStyle.DropDownList
    };
    private readonly Label _gitBranch = new() { AutoSize = true, Anchor = AnchorStyles.Left, Name = "GitCurrentBranch", Text = "请选择工作区" };
    private readonly Label _gitUncommitted = new() { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(10, 3, 3, 3), Name = "GitUncommittedCount" };
    private readonly ListView _gitBranches = new()
    {
        Dock = DockStyle.Fill, Name = "GitBranches", View = View.Details, HeaderStyle = ColumnHeaderStyle.Nonclickable,
        BorderStyle = BorderStyle.FixedSingle, GridLines = true, FullRowSelect = true, MultiSelect = false,
        HideSelection = false, ShowItemToolTips = true
    };
    private readonly Button _gitFetch = Ui.Button("Fetch", "GitFetch");
    private readonly Button _gitUpdate = Ui.Button("快进更新", "GitFastForward");
    private WorkspaceGit? _git;
    private GitBranch? _gitCurrent;

    private Control CreateGitPanel()
    {
        var panel = Ui.Table();
        for (var row = 0; row < 3; row++) panel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        panel.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var state = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 3, Margin = Padding.Empty };
        state.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        state.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        state.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        state.Controls.Add(_gitBranch, 0, 0);
        state.Controls.Add(_gitUncommitted, 1, 0);
        var workspaceSelector = new TableLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 2, Margin = Padding.Empty };
        workspaceSelector.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        workspaceSelector.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        workspaceSelector.Controls.Add(new Label { Text = "工作区", AutoSize = true, Anchor = AnchorStyles.Left }, 0, 0);
        workspaceSelector.Controls.Add(_gitWorkspaces, 1, 0);
        panel.Controls.Add(workspaceSelector, 0, 0);
        panel.Controls.Add(state, 0, 1);
        panel.Controls.Add(Ui.Toolbar(_gitFetch, _gitUpdate), 0, 2);
        panel.Controls.Add(CreateGitChangesPanel(), 0, 3);

        _gitBranches.Columns.Add("标记");
        _gitBranches.Columns.Add("分支名称");
        _gitBranches.Columns.Add("更新");
        _gitBranches.ClientSizeChanged += (_, _) => SizeGitColumns();
        _gitBranches.DpiChangedAfterParent += (_, _) => SizeGitColumns();
        SizeGitColumns();

        var menu = new ContextMenuStrip { Name = "GitBranchActions", Font = Font };
        foreach (var action in Enum.GetValues<GitAction>())
        {
            var command = menu.Items.Add(GitActionName(action));
            command.Name = "GitAction" + action;
            command.Tag = action;
            command.Click += (_, _) =>
            {
                if (_gitBranches.SelectedItems.Count == 1 && _gitBranches.SelectedItems[0].Tag is GitBranch branch)
                    Run(() => RunGitActionAsync(action, branch));
            };
        }
        void ShowActions(ListViewItem item, Point position)
        {
            item.Selected = item.Focused = true;
            var branch = (GitBranch)item.Tag!;
            foreach (ToolStripItem command in menu.Items)
                command.Enabled = CanRunGitAction((GitAction)command.Tag!, branch);
            menu.Show(_gitBranches, position);
        }
        _gitBranches.MouseClick += (_, args) =>
        {
            if (args.Button is MouseButtons.Left or MouseButtons.Right && _gitBranches.GetItemAt(args.X, args.Y) is { } item)
                ShowActions(item, args.Location);
        };
        _gitBranches.PreviewKeyDown += (_, args) =>
        {
            if (args.KeyCode is Keys.Enter or Keys.Apps) args.IsInputKey = true;
        };
        _gitBranches.KeyDown += (_, args) =>
        {
            if ((args.KeyCode is Keys.Enter or Keys.Apps || (args.Shift && args.KeyCode == Keys.F10)) &&
                _gitBranches.SelectedItems.Count == 1)
            {
                var item = _gitBranches.SelectedItems[0];
                ShowActions(item, new Point(item.Bounds.Left, item.Bounds.Bottom));
                args.SuppressKeyPress = true;
            }
        };
        _gitBranches.Disposed += (_, _) => menu.Dispose();
        Activated += (_, _) =>
        {
            if (_gitWorkspaces.Visible && _workspace is not null) Run(RefreshGitAsync);
        };
        _gitFetch.Click += (_, _) => Run(FetchGitAsync);
        _gitUpdate.Click += (_, _) =>
        {
            if (_gitCurrent is { } branch) Run(() => RunGitActionAsync(GitAction.FastForward, branch));
        };
        return panel;
    }

    private void SizeGitColumns()
    {
        var marker = _gitBranches.LogicalToDeviceUnits(54);
        var distance = _gitBranches.LogicalToDeviceUnits(90);
        var width = _gitBranches.ClientSize.Width - _gitBranches.LogicalToDeviceUnits(20);
        var name = Math.Max(_gitBranches.LogicalToDeviceUnits(160), width - marker - distance);
        if (_gitBranches.Columns[0].Width != marker) _gitBranches.Columns[0].Width = marker;
        if (_gitBranches.Columns[1].Width != name) _gitBranches.Columns[1].Width = name;
        if (_gitBranches.Columns[2].Width != distance) _gitBranches.Columns[2].Width = distance;
    }

    private static string GitActionName(GitAction action) => action switch
    {
        GitAction.FastForward => "快进式更新",
        GitAction.Switch => "切换",
        GitAction.Commit => "提交",
        GitAction.Push => "推送",
        GitAction.Merge => "合并",
        GitAction.Rebase => "变基合并",
        _ => throw new ArgumentOutOfRangeException(nameof(action))
    };

    private bool CanRunGitAction(GitAction action, GitBranch branch)
    {
        var current = branch == _gitCurrent;
        return action switch
        {
            GitAction.FastForward => current && branch.CanUpdate,
            GitAction.Switch => !current,
            GitAction.Commit => current,
            GitAction.Push => branch.CanPush,
            GitAction.Merge or GitAction.Rebase => _gitCurrent is not null && (!current || branch.CanUpdate),
            _ => false
        };
    }

    private void UpdateGitButtons(bool idle)
    {
        _gitWorkspaces.Enabled = idle && _gitWorkspaces.Items.Count > 0;
        _gitFetch.Enabled = idle && _git is not null;
        _gitUpdate.Enabled = idle && _gitCurrent?.CanUpdate == true;
        _gitBranches.Enabled = idle && _git is not null;
        _gitFiles.Enabled = idle && _git is not null;
    }

    private async Task RefreshGitAsync()
    {
        var previousRoot = _git?.RootPath;
        var selectedPath = _gitFiles.SelectedItems.Count == 1 && _gitFiles.SelectedItems[0].Tag is GitChange selected ? selected.Path : null;
        _git = null;
        _gitCurrent = null;
        _gitBranches.Items.Clear();
        _gitFiles.Items.Clear();
        _gitUncommitted.Text = "";
        if (_workspace is not { } workspace)
        {
            _gitBranch.Text = "请选择工作区";
            return;
        }
        if (!Directory.Exists(workspace.RootPath))
        {
            _gitBranch.Text = "工作区目录不可用";
            return;
        }
        try
        {
            var git = await WorkspaceGit.OpenAsync(workspace.RootPath);
            if (git is null)
            {
                _gitBranch.Text = "工作区不在 Git 工作树中";
                return;
            }
            var head = await git.ReadHeadAsync();
            var branches = await git.ReadBranchesAsync();
            var changes = await git.ReadChangesAsync();
            _gitCurrent = branches.FirstOrDefault(branch => branch.Name == head);
            _gitBranches.BeginUpdate();
            try
            {
                if (head is not null && _gitCurrent is null)
                {
                    _gitCurrent = new GitBranch(head, "", "", "", "", false);
                    AddGitBranch(_gitCurrent);
                }
                foreach (var branch in branches) AddGitBranch(branch);
            }
            finally { _gitBranches.EndUpdate(); }
            _gitBranch.Text = head ?? "当前处于分离 HEAD";
            _gitUncommitted.Text = $"{changes.Count}个未提交";
            _git = git;
            FillGitFiles(changes, git.RootPath == previousRoot ? selectedPath : null);
        }
        catch (Win32Exception exception) when (exception.NativeErrorCode == 2)
        {
            _gitBranch.Text = "找不到 Git，请检查 PATH";
        }
        catch (Exception exception) when (exception is Win32Exception or InvalidOperationException)
        {
            _gitBranch.Text = exception.Message;
        }
    }

    private void AddGitBranch(GitBranch branch)
    {
        var marker = branch == _gitCurrent ? "★" : "";
        _gitBranches.Items.Add(new ListViewItem([marker, branch.Name, branch.Distance])
        {
            Tag = branch, ToolTipText = branch.Name
        });
    }

    private async Task FetchGitAsync()
    {
        if (_git is not { } git) return;
        _status.Text = "Git · 正在 Fetch…";
        try { await git.FetchAsync(); }
        finally { await RefreshGitAsync(); }
        _status.Text = "Git · Fetch 完成";
    }

    private async Task RunGitActionAsync(GitAction action, GitBranch branch)
    {
        if (_workspace is not { } workspace || _git is not { } git || !CanRunGitAction(action, branch)) return;
        var current = _gitCurrent?.Name;
        var title = GitActionName(action);
        var discardAttempted = false;
        try
        {
            if (!await ConfirmEditsAsync()) return;
            var changes = await git.ReadChangesAsync();
            _gitUncommitted.Text = $"{changes.Count}个未提交";
            var save = DialogResult.None;
            if (action == GitAction.Commit)
            {
                if (changes.Count == 0) throw new InvalidOperationException("没有需要提交的文件。");
                save = DialogResult.Yes;
            }
            else if (changes.Count > 0)
            {
                save = AskGitDirty(changes.Count, current, allowDiscard: action == GitAction.Switch);
                if (save is not (DialogResult.Yes or DialogResult.No or DialogResult.Ignore)) return;
                if (save == DialogResult.Ignore)
                {
                    if (!ConfirmGitDiscard($"当前仓库的全部 {changes.Count} 个未提交文件（含未跟踪文件）")) return;
                    discardAttempted = true;
                    _status.Text = "Git · 正在放弃所有更改…";
                    await git.DiscardAsync(current, changes.Files, all: true);
                }
            }
            if (save == DialogResult.Yes)
            {
                var message = AskGitCommit(current!);
                if (message is null) return;
                _status.Text = "Git · 正在提交…";
                await git.CommitAsync(current!, message);
            }
            if (action != GitAction.Commit)
            {
                _status.Text = $"Git · 正在{title}…";
                await git.ExecuteAsync(action, branch, current, stash: save == DialogResult.No);
            }
            if (WorkspaceGit.ChangesTree(action)) await RescanWorkspaceAsync(workspace);
            else await RefreshGitAsync();
            _status.Text = $"Git · {title}完成";
        }
        catch
        {
            if (discardAttempted) await RescanWorkspaceAsync(workspace);
            else await RefreshGitAsync();
            throw;
        }
    }

    private DialogResult AskGitDirty(int count, string? current, bool allowDiscard)
    {
        using var dialog = CreateGitDialog("有文件未提交", "GitDirtyPrompt", new Size(430, 126));
        var layout = Ui.Table();
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label { Text = $"有文件未提交（{count} 个文件）", AutoSize = true }, 0, 0);
        var commit = Ui.Button("提交", "GitDirtyCommit", (_, _) => dialog.DialogResult = DialogResult.Yes);
        commit.Enabled = current is not null;
        var stash = Ui.Button("贮藏并恢复", "GitDirtyStash", (_, _) => dialog.DialogResult = DialogResult.No);
        var toolbar = Ui.Toolbar(commit, stash);
        if (allowDiscard)
            toolbar.Controls.Add(Ui.Button("放弃所有更改", "GitDirtyDiscard", (_, _) => dialog.DialogResult = DialogResult.Ignore));
        layout.Controls.Add(toolbar, 0, 1);
        dialog.Controls.Add(layout);
        return dialog.ShowDialog(this);
    }

    private string? AskGitCommit(string current)
    {
        using var dialog = CreateGitDialog("提交", "GitCommitPrompt", new Size(470, 255));
        var message = new TextBox { Dock = DockStyle.Fill, Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, Name = "GitCommitMessage" };
        var commit = Ui.Button("提交", "GitCommitOk", (_, _) => dialog.DialogResult = DialogResult.OK);
        commit.Enabled = false;
        message.TextChanged += (_, _) => commit.Enabled = !string.IsNullOrWhiteSpace(message.Text);
        var cancel = Ui.Button("放弃", "GitCommitCancel", (_, _) => dialog.DialogResult = DialogResult.Cancel);
        var layout = Ui.Table();
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(new Label
        {
            Text = $"提交当前仓库的全部更改（含未跟踪文件）到 {current}",
            Dock = DockStyle.Fill, AutoEllipsis = true, Height = 24
        }, 0, 0);
        layout.Controls.Add(message, 0, 1);
        layout.Controls.Add(Ui.Toolbar(commit, cancel), 0, 2);
        dialog.Controls.Add(layout);
        dialog.CancelButton = cancel;
        dialog.Shown += (_, _) => message.Focus();
        return dialog.ShowDialog(this) == DialogResult.OK ? message.Text.ReplaceLineEndings("\n") : null;
    }

    private Form CreateGitDialog(string title, string name, Size size)
    {
        var dialog = new Form
        {
            Name = name, Text = title, Font = Font, AutoScaleMode = AutoScaleMode.Font, ClientSize = size,
            FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false, KeyPreview = true
        };
        dialog.KeyDown += (_, args) =>
        {
            if (args.KeyCode == Keys.Escape) dialog.DialogResult = DialogResult.Cancel;
        };
        return dialog;
    }
}
