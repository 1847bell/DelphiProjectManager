using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace DelphiBuilder;

public sealed partial class MainForm
{
    private readonly TKCode.Arc.Tabs _tabs = new() { Name = "MainTabs", ContentMargin = new Thickness(0, 6, 0, 0) };
    private readonly TKCode.Arc.TabItem _gitTab = new() { Header = "Git仓库", Name = "GitRepositoryPage" };

    private bool IsGitPage => _tabs.SelectedItem == _gitTab;
    private sealed record ProjectRow(ProjectRecord Project, string RelativePath);

    private void BuildLayout()
    {
        var title = Ui.Heading("Delphi 项目管理器");
        title.FontSize = 18;
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        header.Children.Add(title);
        var headerActions = Ui.Toolbar(_saveLayout, _settingsButton);
        Grid.SetColumn(headerActions, 1);
        header.Children.Add(headerActions);

        var workspacePanel = Pane(Ui.Heading("工作区"), Ui.CompactToolbar(_addWorkspace, _removeWorkspace), _workspaces);
        var createFolder = Ui.Button("新建文件夹", "NewFavoriteFolder", () => Run(CreateFavoriteFolderAsync));
        var renameFolder = Ui.Button("重命名", "RenameFavoriteFolder", () => Run(RenameFavoriteFolderAsync));
        var remove = Ui.Button("移除", "RemoveFavorite", () => Run(RemoveFavoriteAsync));
        var up = Ui.Button("上移", "MoveFavoriteUp", () => Run(() => MoveFavoriteAsync(-1)));
        var down = Ui.Button("下移", "MoveFavoriteDown", () => Run(() => MoveFavoriteAsync(1)));
        _favoriteActions.AddRange([createFolder, renameFolder, remove, up, down]);
        _favorites.AddHandler(TreeViewItem.ExpandedEvent, (_, args) =>
        {
            if (args.Source is not TreeViewItem expanded) return;
            foreach (var folder in _favorites.Items.OfType<TreeViewItem>())
                if (folder != expanded && folder.IsExpanded) folder.IsExpanded = false;
        });
        var favoritePanel = Pane(Ui.Heading("偏好项目"), Ui.CompactToolbar(createFolder, renameFolder, remove, up, down), _favorites);

        _projects.CanUserResizeColumns = true;
        _projects.CanUserSortColumns = false;
        _projects.CanUserReorderColumns = false;
        _projects.Columns.Add(new DataGridTextColumn
        {
            Header = "项目名称", Width = new DataGridLength(150), Binding = new Binding("Project.Name"), FontSize = Ui.BodyFontSize
        });
        _projects.Columns.Add(new DataGridTextColumn
        {
            Header = "相对路径", Width = new DataGridLength(1, DataGridLengthUnitType.Star),
            Binding = new Binding(nameof(ProjectRow.RelativePath)), FontSize = Ui.BodyFontSize
        });
        _projects.LoadingRow += (_, args) => ToolTip.SetTip(args.Row, (args.Row.DataContext as ProjectRow)?.Project.FilePath);
        var projectPanel = Pane(Ui.Heading("工作区项目"), _filter, _projectCount, _projects);
        _favoritesSplit = Split(favoritePanel, projectPanel, 0.36, 136, 196, vertical: true);
        _detailsSplit = Split(_favoritesSplit, CreateDetailsPanel(), 0.36, 300, 476);
        _workspaceSplit = Split(workspacePanel, _detailsSplit, 0.15, 162, 792);

        _tabs.Items.Add(new TKCode.Arc.TabItem { Header = "项目管理", Name = "ProjectManagementPage", Content = _workspaceSplit });
        _gitTab.Content = CreateGitPanel();
        _tabs.Items.Add(_gitTab);
        _tabs.SelectedIndex = 0;
        _tabs.PropertyChanged += (_, args) =>
        {
            if (args.Property == Avalonia.Controls.Primitives.SelectingItemsControl.SelectedIndexProperty && IsGitPage)
                Run(RefreshGitAsync);
        };
        Content = Pane(header, _tabs, CreateFooter(), fillIndex: 1, margin: 8);
    }

    private Control CreateFooter()
    {
        var footer = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8 };
        _status.VerticalAlignment = VerticalAlignment.Center;
        footer.Children.Add(_status);
        var copyright = new TextBlock { Text = "Copyright (C) 2026 AlexNiu", Name = "Copyright", VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(copyright, 1);
        footer.Children.Add(copyright);
        using var imageStream = typeof(MainForm).Assembly.GetManifestResourceStream("DelphiBuilder.Assets.GitHub.png")!;
        var githubIcon = new Bitmap(imageStream);
        Closed += (_, _) => githubIcon.Dispose();
        var github = Ui.Button("", "GitHubLink", OpenGitHub);
        github.Variant = TKCode.Arc.ButtonVariant.Ghost;
        github.Padding = new Thickness(6, 3);
        github.Content = new Image { Source = githubIcon, Width = 16, Height = 16 };
        AutomationProperties.SetName(github, "GitHub：1847bell");
        ToolTip.SetTip(github, "https://github.com/1847bell/");
        Grid.SetColumn(github, 2);
        footer.Children.Add(github);
        return footer;
    }

    private Control CreateDetailsPanel()
    {
        var targets = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,*"), ColumnSpacing = 8 };
        var configLabel = FieldLabel("启用配置", _configuration);
        var platformLabel = FieldLabel("平台", _platform);
        targets.Children.Add(configLabel);
        Grid.SetColumn(_configuration, 1);
        targets.Children.Add(_configuration);
        Grid.SetColumn(platformLabel, 2);
        targets.Children.Add(platformLabel);
        Grid.SetColumn(_platform, 3);
        targets.Children.Add(_platform);
        var path = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 6 };
        path.Children.Add(_outputPath);
        Grid.SetColumn(_browseOutput, 1);
        path.Children.Add(_browseOutput);
        _projectTitle.Name = "ProjectTitle";
        _projectFile.PropertyChanged += (_, args) =>
        {
            if (args.Property == TextBlock.TextProperty) ToolTip.SetTip(_projectFile, _projectFile.Text);
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_log, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(_log, Avalonia.Controls.Primitives.ScrollBarVisibility.Auto);
        var note = new TextBlock
        {
            Text = "配置切换立即生效。版本和路径需保存后写入项目文件。相对路径以项目目录为基准。",
            TextWrapping = TextWrapping.Wrap
        };
        return Pane(_projectTitle, _projectFile, targets, FieldRow("版本号", _version, _version),
            FieldRow("输出路径", path, _outputPath),
            Ui.CompactToolbar(_build, _cancelBuild, _rescan, _save, _addFavorite, _openExplorer), note, Ui.Heading("编译日志"), _log);
    }

    private static ComboBox CompactComboBox(string name, bool editable = false)
    {
        const double height = 28;
        var comboBox = new ComboBox
        {
            Name = name, IsEditable = editable, MinHeight = height, Padding = new Thickness(12, 2, 0, 2),
            HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Center
        };
        if (editable) comboBox.Resources["TextControlThemeMinHeight"] = height;
        return comboBox;
    }

    private static TextBlock FieldLabel(string text, Control field)
    {
        var label = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetLabeledBy(field, label);
        return label;
    }

    private static Grid FieldRow(string label, Control content, Control field)
    {
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        row.Children.Add(FieldLabel(label, field));
        Grid.SetColumn(content, 1);
        row.Children.Add(content);
        return row;
    }

    private static Grid Pane(params Control[] rows) => Pane(rows, rows.Length - 1, 6);

    private static Grid Pane(Control first, Control second, Control third, int fillIndex, int margin) =>
        Pane([first, second, third], fillIndex, margin);

    private static Grid Pane(Control[] rows, int fillIndex, int margin)
    {
        var pane = new Grid { Margin = new Thickness(margin), RowSpacing = 4 };
        for (var index = 0; index < rows.Length; index++)
        {
            pane.RowDefinitions.Add(new RowDefinition(index == fillIndex ? GridLength.Star : GridLength.Auto));
            Grid.SetRow(rows[index], index);
            pane.Children.Add(rows[index]);
        }
        return pane;
    }

    private void RefreshFavorites(string? selectKey = null)
    {
        selectKey ??= (_favorites.SelectedItem as TreeViewItem)?.Name;
        var expandedKey = _favorites.Items.OfType<TreeViewItem>().FirstOrDefault(node => node.IsExpanded)?.Name;
        Suppress(() =>
        {
            _favorites.Items.Clear();
            TreeViewItem? selected = null;
            foreach (var folder in _store.GetFavoriteFolders(_workspace?.Id ?? 0))
            {
                var node = new TreeViewItem { Header = folder.Name, Name = "Folder" + folder.Id, Tag = folder };
                foreach (var favorite in _store.GetFavorites(folder.Id))
                {
                    var child = new TreeViewItem { Header = favorite.Project.Name, Name = "Favorite" + favorite.Id, Tag = favorite };
                    ToolTip.SetTip(child, favorite.Project.FilePath);
                    node.Items.Add(child);
                    if (child.Name == selectKey) selected = child;
                }
                _favorites.Items.Add(node);
                if (node.Name == selectKey) selected = node;
                node.IsExpanded = node.Name == expandedKey;
            }
            _favorites.SelectedItem = selected;
        });
    }

    private async Task CreateFavoriteFolderAsync()
    {
        if (_workspace is not { } workspace) return;
        if (await Ui.PromptAsync(this, "新建偏好文件夹", "文件夹名称") is { } name)
        {
            var folder = _store.AddFavoriteFolder(workspace.Id, name);
            RefreshFavorites("Folder" + folder.Id);
        }
    }

    private async Task RenameFavoriteFolderAsync()
    {
        var selected = _favorites.SelectedItem as TreeViewItem;
        var folder = selected?.Tag as FavoriteFolderRecord ?? (selected?.Parent as TreeViewItem)?.Tag as FavoriteFolderRecord;
        if (folder is null) return;
        if (await Ui.PromptAsync(this, "重命名偏好文件夹", "文件夹名称", folder.Name) is { } name)
        {
            _store.RenameFavoriteFolder(folder.Id, name);
            RefreshFavorites("Folder" + folder.Id);
        }
    }

    private async Task RemoveFavoriteAsync()
    {
        switch ((_favorites.SelectedItem as TreeViewItem)?.Tag)
        {
            case FavoriteFolderRecord folder:
                if (!await Ui.ConfirmAsync(this, "移除偏好文件夹", $"移除偏好文件夹“{folder.Name}”及其中所有引用？\n不会删除磁盘中的项目文件。", "移除")) return;
                _store.RemoveFavoriteFolder(folder.Id);
                break;
            case FavoriteRecord favorite:
                _store.RemoveFavorite(favorite.Id);
                break;
        }
        RefreshFavorites();
    }

    private Task MoveFavoriteAsync(int delta)
    {
        switch ((_favorites.SelectedItem as TreeViewItem)?.Tag)
        {
            case FavoriteFolderRecord folder: _store.MoveFavoriteFolder(folder.Id, delta); break;
            case FavoriteRecord favorite: _store.MoveFavorite(favorite.Id, delta); break;
        }
        RefreshFavorites();
        return Task.CompletedTask;
    }

    private async Task AddFavoriteAsync()
    {
        if (_activeProject is not { } project || _workspace is not { } workspace) return;
        var folders = _store.GetFavoriteFolders(workspace.Id);
        if (folders.Count == 0)
        {
            await CreateFavoriteFolderAsync();
            folders = _store.GetFavoriteFolders(workspace.Id);
            if (folders.Count == 0) return;
        }
        var picker = new ComboBox
        {
            Name = "FavoriteFolderChoice", ItemsSource = folders, SelectedIndex = 0,
            DisplayMemberBinding = new Binding(nameof(FavoriteFolderRecord.Name)), HorizontalAlignment = HorizontalAlignment.Stretch
        };
        var body = new StackPanel { Margin = new Thickness(20), Spacing = 12, Children = { FieldLabel("选择偏好文件夹", picker), picker } };
        var dialog = Ui.Dialog("添加到偏好文件夹", "FavoriteFolderPicker", body, 425);
        var ok = Ui.Button("添加", "FavoriteFolderOk", () => dialog.Close(picker.SelectedItem));
        ok.IsDefault = true;
        body.Children.Add(Ui.Toolbar(ok, Ui.Button("取消", "FavoriteFolderCancel", dialog.Close)));
        if (await dialog.ShowDialog<FavoriteFolderRecord?>(this) is not { } folder) return;
        _store.AddFavorite(folder.Id, project.Id);
        RefreshFavorites("Folder" + folder.Id);
        _status.Text = "已添加偏好：" + project.Name;
    }
}
