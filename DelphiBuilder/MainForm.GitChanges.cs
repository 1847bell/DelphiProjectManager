using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;

namespace DelphiBuilder;

public sealed partial class MainForm
{
    private readonly DataGrid _gitFiles = CreateGitGrid("GitChangedFiles", nameof(GitFileRow.Path));

    private sealed record GitFileRow(GitChange Change)
    {
        public string Status => $"{Change.Index}{Change.Worktree}";
        public string Path { get; } = GitFileLabel(Change);
    }

    private Control CreateGitChangesPanel()
    {
        var columns = new Grid { ColumnDefinitions = new("47*,53*"), RowDefinitions = new("Auto,*"), ColumnSpacing = 8, RowSpacing = 4 };
        var branchHeading = Ui.Heading("分支");
        var filesHeading = Ui.Heading("当前未提交文件列表");
        var branchBorder = new Border { Child = _gitBranches, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1) };
        columns.Children.Add(branchHeading);
        columns.Children.Add(filesHeading);
        columns.Children.Add(branchBorder);
        columns.Children.Add(_gitFiles);
        Grid.SetColumn(filesHeading, 1);
        Grid.SetRow(branchBorder, 1);
        Grid.SetColumn(_gitFiles, 1);
        Grid.SetRow(_gitFiles, 1);

        _gitFiles.Columns.Add(GitColumn("状态", nameof(GitFileRow.Status), new DataGridLength(76)));
        _gitFiles.Columns.Add(GitColumn("文件", nameof(GitFileRow.Path), new DataGridLength(1, DataGridLengthUnitType.Star)));
        _gitFiles.BorderThickness = new Thickness(1);
        _gitFiles.BorderBrush = Brushes.Gray;
        var discard = new MenuItem { Header = "放弃更改", Name = "GitDiscardFile" };
        discard.Click += (_, _) =>
        {
            if (_gitFiles.SelectedItem is GitFileRow row)
                Run(() => DiscardGitFileAsync(row.Change));
        };
        var menu = new MenuFlyout { Items = { discard } };
        _gitFiles.AddHandler(PointerReleasedEvent, (_, args) =>
        {
            if (args.InitialPressMouseButton != MouseButton.Right || args.Source is not Visual source ||
                source.FindAncestorOfType<DataGridRow>(includeSelf: true) is not { DataContext: GitFileRow row } container) return;
            _gitFiles.Focus();
            _gitFiles.SelectedItem = row;
            menu.ShowAt(container, showAtPointer: true);
            args.Handled = true;
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        return columns;
    }

    private void FillGitFiles(GitChanges changes, string? selectedPath)
    {
        var rows = changes.Files.Select(change => new GitFileRow(change)).ToArray();
        _gitFiles.ItemsSource = rows;
        if (selectedPath is not null)
            _gitFiles.SelectedItem = rows.FirstOrDefault(row => row.Change.Path == selectedPath);
    }

    private async Task DiscardGitFileAsync(GitChange change)
    {
        if (_workspace is not { } workspace || _git is not { } git) return;
        var branch = _gitCurrent?.Name;
        if (!await ConfirmEditsAsync() || !await ConfirmGitDiscardAsync(GitFileLabel(change))) return;
        try { await git.DiscardAsync(branch, [change], all: false); }
        finally { await RescanWorkspaceAsync(workspace); }
        _status.Text = "Git · 已放弃文件更改";
    }

    private static string GitFileLabel(GitChange change) =>
        change.OriginalPath is { } original ? $"{original} → {change.Path}" : change.Path;

    private Task<bool> ConfirmGitDiscardAsync(string scope) => Ui.ConfirmAsync(this, "放弃更改",
        $"确认放弃更改？此功能无法回退。\n\n{scope}", "放弃更改");
}
