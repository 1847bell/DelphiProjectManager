using System.ComponentModel;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;
using Textarea = TKCode.Arc.Textarea;

namespace DelphiBuilder;

public sealed partial class MainForm
{
    private readonly ComboBox _gitWorkspaces = new()
    {
        Name = "GitWorkspaces", HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center,
        DisplayMemberBinding = new Binding(nameof(WorkspaceRecord.Name))
    };
    private readonly TextBlock _gitBranch = new() { Name = "GitCurrentBranch", Text = "请选择工作区" };
    private readonly TextBlock _gitUncommitted = new() { Name = "GitUncommittedCount" };
    private readonly DataGrid _gitBranches = CreateGitGrid("GitBranches", nameof(GitBranchRow.Name));
    private readonly Button _gitFetch = Ui.Button("Fetch", "GitFetch");
    private readonly Button _gitUpdate = Ui.Button("快进更新", "GitFastForward");
    private WorkspaceGit? _git;
    private GitBranch? _gitCurrent;

    private sealed record GitBranchRow(GitBranch Branch, string Marker)
    {
        public string Name => Branch.Name;
        public string Distance => Branch.Distance;
    }

    private enum GitDirtyChoice { Commit, Stash, Discard }

    private Control CreateGitPanel()
    {
        AutomationProperties.SetName(_gitWorkspaces, "工作区");
        var workspaceLabel = new TextBlock { Text = "工作区", VerticalAlignment = VerticalAlignment.Center };
        var workspaceSelector = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8, Children = { workspaceLabel, _gitWorkspaces } };
        Grid.SetColumn(_gitWorkspaces, 1);
        var state = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _gitBranch, _gitUncommitted } };
        var actionsBar = Ui.Toolbar(_gitFetch, _gitUpdate);
        var controls = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 8, Children = { workspaceSelector, actionsBar } };
        Grid.SetColumn(actionsBar, 1);
        var header = new StackPanel { Spacing = 4, Children = { controls, state } };
        var lists = CreateGitChangesPanel();
        var panel = new Grid { RowDefinitions = new("Auto,*"), RowSpacing = 4, Children = { header, lists } };
        Grid.SetRow(lists, 1);

        _gitBranches.GridLinesVisibility = DataGridGridLinesVisibility.All;
        _gitBranches.HorizontalGridLinesBrush = Brushes.Gray;
        _gitBranches.VerticalGridLinesBrush = Brushes.Gray;
        _gitBranches.Columns.Add(GitColumn("标记", nameof(GitBranchRow.Marker), new DataGridLength(74)));
        _gitBranches.Columns.Add(GitColumn("分支名称", nameof(GitBranchRow.Name), new DataGridLength(1, DataGridLengthUnitType.Star), minWidth: 160));
        _gitBranches.Columns.Add(GitColumn("更新", nameof(GitBranchRow.Distance), new DataGridLength(90)));

        var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        var actions = Enum.GetValues<GitAction>();
        var commands = new MenuItem[actions.Length];
        for (var i = 0; i < actions.Length; i++)
        {
            var action = actions[i];
            var command = new MenuItem { Header = GitActionName(action), Name = "GitAction" + action };
            command.Click += (_, _) =>
            {
                if (_gitBranches.SelectedItem is GitBranchRow row)
                    Run(() => RunGitActionAsync(action, row.Branch));
            };
            commands[i] = command;
            menu.Items.Add(command);
        }

        void ShowActions(GitBranchRow row, Control anchor, bool showAtPointer)
        {
            _gitBranches.SelectedItem = row;
            for (var i = 0; i < actions.Length; i++)
                commands[i].IsEnabled = CanRunGitAction(actions[i], row.Branch);
            menu.ShowAt(anchor, showAtPointer);
        }

        _gitBranches.AddHandler(PointerReleasedEvent, (_, args) =>
        {
            if (args.InitialPressMouseButton is MouseButton.Left or MouseButton.Right &&
                args.Source is Visual source && source.FindAncestorOfType<DataGridRow>(includeSelf: true) is { DataContext: GitBranchRow row } container)
            {
                _gitBranches.Focus();
                ShowActions(row, container, showAtPointer: true);
                args.Handled = true;
            }
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        _gitBranches.AddHandler(KeyDownEvent, (_, args) =>
        {
            if ((args.Key is Key.Enter or Key.Apps || (args.Key == Key.F10 && args.KeyModifiers.HasFlag(KeyModifiers.Shift))) &&
                _gitBranches.SelectedItem is GitBranchRow row)
            {
                Control? container = _gitBranches.GetVisualDescendants().OfType<DataGridRow>()
                    .FirstOrDefault(candidate => ReferenceEquals(candidate.DataContext, row));
                ShowActions(row, container ?? _gitBranches, showAtPointer: false);
                args.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        Activated += (_, _) =>
        {
            if (IsGitPage && _workspace is not null) Run(RefreshGitAsync);
        };
        _gitFetch.Click += (_, _) => Run(FetchGitAsync);
        _gitUpdate.Click += (_, _) =>
        {
            if (_gitCurrent is { } branch) Run(() => RunGitActionAsync(GitAction.FastForward, branch));
        };
        return panel;
    }

    private static DataGrid CreateGitGrid(string name, string tooltipProperty)
    {
        var grid = new DataGrid
        {
            Name = name, AutoGenerateColumns = false, IsReadOnly = true, SelectionMode = DataGridSelectionMode.Single,
            HeadersVisibility = DataGridHeadersVisibility.Column, CanUserSortColumns = false, CanUserReorderColumns = false,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto
        };
        grid.Styles.Add(new Style(selector => selector.OfType<DataGridRow>())
        {
            Setters = { new Setter(ToolTip.TipProperty, new Binding(tooltipProperty)) }
        });
        return grid;
    }

    private static DataGridTextColumn GitColumn(string header, string property, DataGridLength width, double minWidth = 0) => new()
    {
        Header = header, Binding = new Binding(property), Width = width, MinWidth = minWidth, FontSize = Ui.BodyFontSize
    };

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
        _gitWorkspaces.IsEnabled = idle && _gitWorkspaces.Items.Count > 0;
        _gitFetch.IsEnabled = idle && _git is not null;
        _gitUpdate.IsEnabled = idle && _gitCurrent?.CanUpdate == true;
        _gitBranches.IsEnabled = idle && _git is not null;
        _gitFiles.IsEnabled = idle && _git is not null;
    }

    private async Task RefreshGitAsync()
    {
        var previousRoot = _git?.RootPath;
        var selectedPath = (_gitFiles.SelectedItem as GitFileRow)?.Change.Path;
        _git = null;
        _gitCurrent = null;
        _gitBranches.ItemsSource = Array.Empty<GitBranchRow>();
        _gitFiles.ItemsSource = Array.Empty<GitFileRow>();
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
            if (head is not null && _gitCurrent is null)
            {
                _gitCurrent = new GitBranch(head, "", "", "", "", false);
                branches = [_gitCurrent, .. branches];
            }
            _gitBranches.ItemsSource = branches.Select(branch => new GitBranchRow(branch, branch == _gitCurrent ? "★" : "")).ToArray();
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
            GitDirtyChoice? save = null;
            if (action == GitAction.Commit)
            {
                if (changes.Count == 0) throw new InvalidOperationException("没有需要提交的文件。");
                save = GitDirtyChoice.Commit;
            }
            else if (changes.Count > 0)
            {
                save = await AskGitDirtyAsync(changes.Count, current, allowDiscard: action == GitAction.Switch);
                if (save is null) return;
                if (save == GitDirtyChoice.Discard)
                {
                    if (!await ConfirmGitDiscardAsync($"当前仓库的全部 {changes.Count} 个未提交文件（含未跟踪文件）")) return;
                    discardAttempted = true;
                    _status.Text = "Git · 正在放弃所有更改…";
                    await git.DiscardAsync(current, changes.Files, all: true);
                }
            }
            if (save == GitDirtyChoice.Commit)
            {
                var message = await AskGitCommitAsync(current!);
                if (message is null) return;
                _status.Text = "Git · 正在提交…";
                await git.CommitAsync(current!, message);
            }
            if (action != GitAction.Commit)
            {
                _status.Text = $"Git · 正在{title}…";
                await git.ExecuteAsync(action, branch, current, stash: save == GitDirtyChoice.Stash);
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

    private Task<GitDirtyChoice?> AskGitDirtyAsync(int count, string? current, bool allowDiscard)
    {
        var commit = Ui.Button("提交", "GitDirtyCommit");
        commit.IsEnabled = current is not null;
        var stash = Ui.Button("贮藏并恢复", "GitDirtyStash");
        var toolbar = Ui.Toolbar(commit, stash);
        var layout = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 12,
            Children = { new TextBlock { Text = $"有文件未提交（{count} 个文件）" }, toolbar }
        };
        var dialog = Ui.Dialog("有文件未提交", "GitDirtyPrompt", layout, 430);
        commit.Click += (_, _) => dialog.Close(GitDirtyChoice.Commit);
        stash.Click += (_, _) => dialog.Close(GitDirtyChoice.Stash);
        if (allowDiscard)
            toolbar.Children.Add(Ui.Button("放弃所有更改", "GitDirtyDiscard", () => dialog.Close(GitDirtyChoice.Discard)));
        return dialog.ShowDialog<GitDirtyChoice?>(this);
    }

    private Task<string?> AskGitCommitAsync(string current)
    {
        var message = new Textarea { Name = "GitCommitMessage", IsResizable = false, FrameHeight = 136 };
        AutomationProperties.SetName(message, "提交说明");
        var commit = Ui.Button("提交", "GitCommitOk");
        commit.IsEnabled = false;
        message.TextChanged += (_, _) => commit.IsEnabled = !string.IsNullOrWhiteSpace(message.Text);
        var cancel = Ui.Button("放弃", "GitCommitCancel");
        var layout = new StackPanel
        {
            Margin = new Thickness(16), Spacing = 12,
            Children =
            {
                new TextBlock { Text = $"提交当前仓库的全部更改（含未跟踪文件）到 {current}", TextWrapping = TextWrapping.Wrap },
                message,
                Ui.Toolbar(commit, cancel)
            }
        };
        var dialog = Ui.Dialog("提交", "GitCommitPrompt", layout, 470);
        commit.Click += (_, _) => dialog.Close(message.Text?.ReplaceLineEndings("\n"));
        cancel.Click += (_, _) => dialog.Close();
        dialog.Opened += (_, _) => message.Focus();
        return dialog.ShowDialog<string?>(this);
    }
}
