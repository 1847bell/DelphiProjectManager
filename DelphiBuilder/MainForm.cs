using System.Diagnostics;
using System.Text;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DelphiBuilder;

public sealed partial class MainForm : Window
{
    private readonly AppStore _store;
    private readonly ProjectService _projectService = new();
    private readonly BuildService _buildService;
    private AppSettings _settings;
    private readonly ListBox _workspaces = new() { Name = "Workspaces", DisplayMemberBinding = new Avalonia.Data.Binding(nameof(WorkspaceRecord.Name)) };
    private readonly TreeView _favorites = new() { Name = "Favorites" };
    private readonly DataGrid _projects = new() { Name = "Projects", IsReadOnly = true, AutoGenerateColumns = false,
        SelectionMode = DataGridSelectionMode.Single, HeadersVisibility = DataGridHeadersVisibility.Column };
    private readonly TextBox _filter = new TKCode.Arc.Input { Name = "ProjectFilter", PlaceholderText = "输入项目名称，按完整字符串包含匹配…" };
    private readonly TextBlock _projectCount = new() { Name = "ProjectCount" };
    private readonly TextBlock _projectTitle = Ui.Heading("请选择项目");
    private readonly TextBlock _projectFile = new() { Name = "ProjectFile", TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ComboBox _configuration = CompactComboBox("ActiveConfiguration");
    private readonly ComboBox _platform = CompactComboBox("ActivePlatform");
    private readonly TextBox _version = new TKCode.Arc.Input { Name = "ProjectVersion", Size = TKCode.Arc.ControlSize.Small };
    private readonly ComboBox _outputPath = CompactComboBox("ProjectOutputPath", editable: true);
    private readonly TextBox _log = new() { Name = "BuildLog", IsReadOnly = true, AcceptsReturn = true,
        FontFamily = new FontFamily("Consolas, Microsoft YaHei UI"), TextWrapping = TextWrapping.NoWrap };
    private readonly TextBlock _status = new() { Text = "就绪", Name = "Status", TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TKCode.Arc.Button _build;
    private readonly TKCode.Arc.Button _cancelBuild;
    private readonly TKCode.Arc.Button _save;
    private readonly TKCode.Arc.Button _rescan;
    private readonly TKCode.Arc.Button _addFavorite;
    private readonly TKCode.Arc.Button _openExplorer;
    private readonly TKCode.Arc.Button _browseOutput;
    private readonly Button _settingsButton;
    private readonly Button _saveLayout;
    private readonly TKCode.Arc.Button _addWorkspace;
    private readonly TKCode.Arc.Button _removeWorkspace;
    private readonly List<Control> _favoriteActions = [];
    private readonly CancellationTokenSource _lifetime = new();
    private readonly StringBuilder _pendingLog = new();
    private readonly DispatcherTimer _logTimer = new() { Interval = TimeSpan.FromMilliseconds(70) };
    private IReadOnlyList<ProjectRecord> _workspaceProjects = [];
    private WorkspaceRecord? _workspace;
    private ProjectRecord? _activeProject;
    private ProjectEvaluation? _evaluation;
    private CancellationTokenSource? _buildCancellation;
    private Task _operation = Task.CompletedTask;
    private bool _suppress;
    private bool _busy;
    private bool _closing;
    private bool _allowClose;

    public MainForm(AppStore store)
    {
        _store = store;
        _settings = store.LoadSettings();
        _buildService = new BuildService(_projectService);
        Title = "Delphi 项目管理器";
        Name = "MainForm";
        using (var iconStream = typeof(MainForm).Assembly.GetManifestResourceStream("DelphiBuilder.Assets.App.ico")!)
            Icon = new WindowIcon(iconStream);
        FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
        Width = 1500;
        Height = 880;
        MinWidth = 1100;
        MinHeight = 680;
        _build = Ui.Button("编译", "BuildProject", () => Run(BuildAsync));
        _build.Variant = TKCode.Arc.ButtonVariant.Primary;
        _cancelBuild = Ui.Button("取消编译", "CancelBuild", () => _buildCancellation?.Cancel());
        _save = Ui.Button("保存修改", "SaveProject", () => Run(SaveCurrentAsync));
        _rescan = Ui.Button("更新工作区文件", "RescanWorkspace", () => Run(RescanAsync));
        _addFavorite = Ui.Button("添加偏好", "AddFavorite", () => Run(AddFavoriteAsync));
        _openExplorer = Ui.Button("在资源管理器中打开", "OpenExplorer", () => Run(OpenExplorerAsync));
        _browseOutput = Ui.Button("浏览…", "BrowseOutputPath", () => Run(BrowseOutputAsync));
        _browseOutput.Size = TKCode.Arc.ControlSize.Small;
        _settingsButton = Ui.Button("设置", "OpenSettings", () => Run(OpenSettingsAsync));
        _saveLayout = Ui.Button("保存布局", "SaveLayout", () => Run(SaveLayoutAsync));
        _addWorkspace = Ui.Button("添加工作区", "AddWorkspace", () => Run(AddWorkspaceAsync));
        _removeWorkspace = Ui.Button("移除", "RemoveWorkspace", () => Run(RemoveWorkspaceAsync));
        BuildLayout();
        _platform.ItemsSource = new[] { "Win32", "Win64" };
        _workspaces.SelectionChanged += (_, _) => SelectWorkspace(_workspaces.SelectedItem);
        _gitWorkspaces.SelectionChanged += (_, _) => SelectWorkspace(_gitWorkspaces.SelectedItem);
        _projects.SelectionChanged += (_, _) => SelectListProject();
        _projects.AddHandler(InputElement.PointerPressedEvent, (_, args) =>
        {
            if (args.GetCurrentPoint(_projects).Properties.IsLeftButtonPressed &&
                (args.Source as Avalonia.Visual)?.FindAncestorOfType<DataGridRow>(includeSelf: true)?.DataContext == _projects.SelectedItem)
                SelectListProject();
        }, RoutingStrategies.Tunnel);
        _favorites.SelectionChanged += (_, _) => SelectFavoriteProject(_favorites.SelectedItem as TreeViewItem);
        _favorites.AddHandler(InputElement.PointerPressedEvent, (_, args) =>
        {
            if (args.GetCurrentPoint(_favorites).Properties.IsLeftButtonPressed &&
                (args.Source as Avalonia.Visual)?.FindAncestorOfType<TreeViewItem>(includeSelf: true) is { } node &&
                node == _favorites.SelectedItem)
                SelectFavoriteProject(node);
        }, RoutingStrategies.Tunnel);
        _filter.PropertyChanged += (_, args) => { if (!_suppress && args.Property == TextBox.TextProperty) ApplyFilter(); };
        _configuration.SelectionChanged += (_, _) =>
        {
            if (!_suppress && _configuration.SelectedItem is string selected && selected != _evaluation?.Configuration)
                Run(() => ChangeTargetAsync(selected, _evaluation?.Platform ?? "Win32"));
        };
        _platform.SelectionChanged += (_, _) =>
        {
            if (!_suppress && _platform.SelectedItem is string selected && selected != _evaluation?.Platform)
                Run(() => ChangeTargetAsync(_evaluation?.Configuration ?? "", selected));
        };
        _version.PropertyChanged += (_, args) => { if (args.Property == TextBox.TextProperty) UpdateButtons(); };
        _outputPath.PropertyChanged += (_, args) => { if (args.Property == ComboBox.TextProperty) UpdateButtons(); };
        _logTimer.Tick += (_, _) => FlushLog();
        _logTimer.Start();
        Closing += OnClosing;
        RestoreWindowLayout();
        Opened += (_, _) =>
        {
            Run(InitializeAsync);
        };
        UpdateButtons();
    }

    private void SelectListProject()
    {
        if (!_suppress && (_projects.SelectedItem as ProjectRow)?.Project is { } project && project.Id != _activeProject?.Id)
            Run(() => SelectProjectAsync(project));
    }

    private void SelectFavoriteProject(TreeViewItem? node)
    {
        if (!_suppress && node?.Tag is FavoriteRecord favorite && favorite.Project.Id != _activeProject?.Id)
            Run(() => SelectProjectAsync(favorite.Project, fromFavorite: true));
    }

    private bool HasEdits => _evaluation is not null &&
        (_version.Text != _evaluation.Version || _outputPath.Text != _evaluation.OutputPath);

    private async void Run(Func<Task> action)
    {
        if (_busy || _closing) return;
        _busy = true;
        UpdateButtons();
        _operation = ExecuteAsync(action);
        await _operation;
    }

    private async Task ExecuteAsync(Func<Task> action)
    {
        try { await action(); }
        catch (OperationCanceledException) { _status.Text = "操作已取消"; }
        catch (Exception exception)
        {
            _status.Text = exception.Message;
            RestoreSelection();
            if (!_closing) await Ui.ShowErrorAsync(this, exception);
        }
        finally { _busy = false; UpdateButtons(); }
    }

    private void UpdateButtons()
    {
        if (_build is null) return;
        var idle = !_busy && !_closing;
        var selected = _activeProject is not null && _evaluation is not null;
        _workspaces.IsEnabled = _projects.IsEnabled = _favorites.IsEnabled = _filter.IsEnabled = idle;
        _addWorkspace.IsEnabled = _settingsButton.IsEnabled = _saveLayout.IsEnabled = idle;
        _removeWorkspace.IsEnabled = idle && _workspace is not null;
        foreach (var action in _favoriteActions) action.IsEnabled = idle && _workspace is not null;
        _configuration.IsEnabled = _platform.IsEnabled = _version.IsEnabled = _outputPath.IsEnabled = _browseOutput.IsEnabled = idle && selected;
        _save.IsEnabled = idle && selected && HasEdits;
        _build.IsEnabled = _addFavorite.IsEnabled = _openExplorer.IsEnabled = idle && selected;
        _rescan.IsEnabled = idle && _workspace is not null;
        _cancelBuild.IsEnabled = _buildCancellation is not null && !_buildCancellation.IsCancellationRequested;
        _gitTab.IsEnabled = idle || IsGitPage;
        UpdateGitButtons(idle);
    }

    private void Suppress(Action action)
    {
        var previous = _suppress;
        _suppress = true;
        try { action(); }
        finally { _suppress = previous; }
    }

    private async Task InitializeAsync()
    {
        RefreshWorkspaces();
        if (long.TryParse(_store.GetState("workspace"), out var id) &&
            _workspaces.Items.Cast<WorkspaceRecord>().FirstOrDefault(item => item.Id == id) is { } previous)
            await LoadWorkspaceAsync(previous);
        else if (_workspaces.Items.FirstOrDefault() is WorkspaceRecord first)
            await LoadWorkspaceAsync(first);
        if (long.TryParse(_store.GetState("project"), out var projectId) && _store.GetProject(projectId) is { } project && project.WorkspaceId == _workspace?.Id)
            await ActivateProjectAsync(project);
        _status.Text = "就绪 · 数据库：" + Path.Combine(AppContext.BaseDirectory, "delphi-builder.db");
        await ApplySettingsAsync(_settings, persist: false);
        if (_settings.McpEnabled) _status.Text += " · MCP 已启用（stdio）";
    }

    private void RefreshWorkspaces()
    {
        Suppress(() =>
        {
            _workspaces.Items.Clear();
            _gitWorkspaces.Items.Clear();
            foreach (var workspace in _store.GetWorkspaces())
            {
                _workspaces.Items.Add(workspace);
                _gitWorkspaces.Items.Add(workspace);
            }
            RestoreWorkspaceSelection();
        });
    }

    private void SelectWorkspace(object? item)
    {
        if (!_suppress && item is WorkspaceRecord workspace && workspace.Id != _workspace?.Id)
            Run(() => SwitchWorkspaceAsync(workspace));
    }

    private void RestoreWorkspaceSelection()
    {
        _workspaces.SelectedItem = _workspaces.Items.Cast<WorkspaceRecord>().FirstOrDefault(item => item.Id == _workspace?.Id);
        _gitWorkspaces.SelectedIndex = _workspaces.SelectedIndex;
    }

    private async Task LoadWorkspaceAsync(WorkspaceRecord workspace)
    {
        _workspace = workspace;
        _store.SetState("workspace", workspace.Id.ToString());
        RefreshFavorites();
        _workspaceProjects = await Task.Run(() => _store.GetProjects(workspace.Id), _lifetime.Token);
        Suppress(() =>
        {
            RestoreWorkspaceSelection();
            _filter.Clear();
            ApplyFilter();
        });
        _status.Text = $"{workspace.Name} · {workspace.RootPath} · {_workspaceProjects.Count} 个项目";
        if (IsGitPage) await RefreshGitAsync();
    }

    private void ApplyFilter()
    {
        var query = _filter.Text ?? "";
        // Deliberately one contiguous, case-insensitive substring; never split into words.
        var root = _workspace?.RootPath;
        var filtered = _workspaceProjects.Where(project => project.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(project => new ProjectRow(project, root is null ? project.FilePath : Path.GetRelativePath(root, project.FilePath))).ToList();
        Suppress(() =>
        {
            _projects.ItemsSource = filtered;
            _projects.SelectedItem = filtered.FirstOrDefault(row => row.Project.Id == _activeProject?.Id);
        });
        _projectCount.Text = $"{filtered.Count} / {_workspaceProjects.Count} 个项目";
    }

    private async Task SwitchWorkspaceAsync(WorkspaceRecord selected)
    {
        if (!await ConfirmEditsAsync()) { RestoreSelection(); return; }
        ClearProject();
        await LoadWorkspaceAsync(selected);
    }

    private async Task SelectProjectAsync(ProjectRecord project, bool fromFavorite = false)
    {
        project = _store.GetProject(project.Id) ?? throw new InvalidOperationException("该项目已被移除，请重新扫描工作区。");
        if (!await ConfirmEditsAsync()) { RestoreSelection(); return; }
        if (project.WorkspaceId != _workspace?.Id)
            throw new InvalidOperationException("该项目不属于当前工作区，请先切换工作区。");
        if (fromFavorite) Suppress(() => { _filter.Clear(); ApplyFilter(); });
        await ActivateProjectAsync(project);
    }

    private async Task ActivateProjectAsync(ProjectRecord project, string? configuration = null, string? platform = null)
    {
        _status.Text = "读取项目：" + project.Name;
        var evaluation = await Task.Run(() => _projectService.Load(project.FilePath,
            configuration ?? (string.IsNullOrEmpty(project.ActiveConfiguration) ? null : project.ActiveConfiguration),
            platform ?? project.Platform, _settings.Environment), _lifetime.Token);
        _store.SetActiveTarget(project.Id, evaluation.Configuration, evaluation.Platform);
        _store.SetState("project", project.Id.ToString());
        _activeProject = project with { ActiveConfiguration = evaluation.Configuration, Platform = evaluation.Platform };
        _evaluation = evaluation;
        DisplayEvaluation();
        RestoreSelection();
        _status.Text = $"{project.Name} · {evaluation.Configuration} / {evaluation.Platform}";
    }

    private void DisplayEvaluation()
    {
        if (_evaluation is not { } evaluation) return;
        Suppress(() =>
        {
            _projectTitle.Text = _activeProject!.Name;
            _projectFile.Text = evaluation.ProjectFile;
            _configuration.Items.Clear();
            foreach (var configuration in evaluation.Configurations) _configuration.Items.Add(configuration.Name);
            if (!_configuration.Items.Contains(evaluation.Configuration)) _configuration.Items.Add(evaluation.Configuration);
            _configuration.SelectedItem = evaluation.Configuration;
            _platform.SelectedItem = evaluation.Platform;
            _version.Text = evaluation.Version;
            _outputPath.Items.Clear();
            foreach (var history in _store.GetOutputHistory(_activeProject.Id, _settings.OutputPathHistoryLimit))
                _outputPath.Items.Add(history);
            _outputPath.Text = evaluation.OutputPath;
        });
    }

    private void RestoreSelection()
    {
        Suppress(() =>
        {
            RestoreWorkspaceSelection();
            _projects.SelectedItem = _projects.ItemsSource?.Cast<ProjectRow>().FirstOrDefault(row => row.Project.Id == _activeProject?.Id);
            if (_evaluation is not null)
            {
                _configuration.SelectedItem = _evaluation.Configuration;
                _platform.SelectedItem = _evaluation.Platform;
            }
        });
    }

    private void ClearProject()
    {
        _activeProject = null;
        _evaluation = null;
        Suppress(() =>
        {
            _projectTitle.Text = "请选择项目";
            _projectFile.Text = "";
            _projects.SelectedItem = null;
            _configuration.Items.Clear();
            _platform.SelectedIndex = -1;
            _version.Clear();
            _outputPath.Items.Clear();
            _outputPath.Text = "";
        });
    }

    private async Task ChangeTargetAsync(string configuration, string platform)
    {
        if (_activeProject is null) return;
        if (!await ConfirmEditsAsync()) { RestoreSelection(); return; }
        await ActivateProjectAsync(_activeProject, configuration, platform);
    }

    private async Task<bool> ConfirmEditsAsync()
    {
        if (!HasEdits) return true;
        var answer = await Ui.ChooseAsync(this, "未保存修改", "版本号或输出路径尚未保存。是否保存修改？",
            ["保存", "放弃修改", "取消"], defaultChoice: 2);
        if (answer == 1) await SaveCurrentAsync();
        else if (answer == 2) DisplayEvaluation();
        else return false;
        return true;
    }

    private async Task SaveCurrentAsync()
    {
        if (_activeProject is null || _evaluation is null) return;
        var project = _activeProject;
        var target = _evaluation;
        var version = _version.Text ?? "";
        var output = _outputPath.Text ?? "";
        await Task.Run(() => _projectService.Save(project.FilePath, target.Configuration, target.Platform, version, output), _lifetime.Token);
        _store.AddOutputHistory(project.Id, output, _settings.OutputPathHistoryLimit);
        await ActivateProjectAsync(project, target.Configuration, target.Platform);
        if (IsGitPage) await RefreshGitAsync();
        _status.Text = "已保存到 .dproj：" + project.FilePath;
    }

    private async Task BrowseOutputAsync()
    {
        if (_evaluation is null) return;
        var path = _outputPath.Text;
        var candidate = Path.GetFullPath(string.IsNullOrEmpty(path) ? "." : path, Path.GetDirectoryName(_evaluation.ProjectFile)!);
        if (await Ui.PickFolderAsync(this, "选择项目输出目录", candidate) is { } selected) _outputPath.Text = selected;
    }

    private async Task AddWorkspaceAsync()
    {
        if (!await ConfirmEditsAsync()) return;
        if (await Ui.PickFolderAsync(this, "选择工作区根目录（递归扫描所有 .dproj）") is not { } path) return;
        var workspace = _store.AddWorkspace(path);
        RefreshWorkspaces();
        ClearProject();
        await ScanAndLoadAsync(workspace);
    }

    private async Task RescanAsync()
    {
        if (_workspace is not { } workspace || !await ConfirmEditsAsync()) return;
        await RescanWorkspaceAsync(workspace);
    }

    private async Task RescanWorkspaceAsync(WorkspaceRecord workspace)
    {
        var previousId = _activeProject?.Id;
        await ScanAndLoadAsync(workspace);
        if (previousId is { } id && _store.GetProject(id) is { } project)
            await ActivateProjectAsync(project);
        else ClearProject();
    }

    private async Task ScanAndLoadAsync(WorkspaceRecord workspace)
    {
        _status.Text = "扫描工作区：" + workspace.RootPath;
        var summary = await Task.Run(() => _store.ScanWorkspace(workspace, _lifetime.Token), _lifetime.Token);
        await LoadWorkspaceAsync(workspace);
        _status.Text = $"扫描完成 · {summary.ProjectCount} 个项目 · {summary.Warnings.Count} 条提示";
        if (summary.Warnings.Count > 0)
            await Ui.MessageAsync(this, "工作区扫描提示", string.Join(Environment.NewLine, summary.Warnings));
    }

    private async Task RemoveWorkspaceAsync()
    {
        if (_workspace is not { } workspace || !await ConfirmEditsAsync()) return;
        if (!await Ui.ConfirmAsync(this, "移除工作区", $"从列表移除工作区“{workspace.Name}”？\n仅删除数据库记录及该工作区的偏好文件夹和项目引用，不删除磁盘文件。", "移除")) return;
        _store.RemoveWorkspace(workspace.Id);
        _workspace = null;
        _workspaceProjects = [];
        ClearProject();
        RefreshWorkspaces();
        RefreshFavorites();
        ApplyFilter();
        if (_workspaces.Items.FirstOrDefault() is WorkspaceRecord first) await LoadWorkspaceAsync(first);
        else _status.Text = "请添加工作区";
    }

    private Task OpenExplorerAsync()
    {
        if (_activeProject is not null)
        {
            var start = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
            start.ArgumentList.Add("/select,");
            start.ArgumentList.Add(_activeProject.FilePath);
            Process.Start(start)?.Dispose();
        }
        return Task.CompletedTask;
    }

    private async void OpenGitHub()
    {
        try
        {
            Process.Start(new ProcessStartInfo("https://github.com/1847bell/") { UseShellExecute = true })?.Dispose();
        }
        catch (Exception exception) { await Ui.ShowErrorAsync(this, exception); }
    }

    private async Task OpenSettingsAsync()
    {
        if (!await ConfirmEditsAsync()) return;
        var dialog = new SettingsForm(_settings);
        if (await dialog.ShowDialog<AppSettings?>(this) is not { } settings) return;
        await ApplySettingsAsync(settings);
        if (_activeProject is not null) await ActivateProjectAsync(_activeProject);
        _status.Text = _settings.McpEnabled ? "设置已保存 · MCP 已启用（stdio）" : "设置已保存 · MCP 已关闭";
    }

    private async Task BuildAsync()
    {
        if (_activeProject is null || _evaluation is null || !await ConfirmEditsAsync()) return;
        // A discarded draft must not remain visible as if it were being compiled.
        DisplayEvaluation();
        await ExecuteBuildAsync(_activeProject, _evaluation.Configuration, _evaluation.Platform,
            rebuild: false, _lifetime.Token, captureLog: false);
    }

    private void FlushLog()
    {
        if (_pendingLog.Length == 0) return;
        _log.Text += _pendingLog.ToString();
        _log.CaretIndex = _log.Text.Length;
        _pendingLog.Clear();
    }

    private async void OnClosing(object? sender, WindowClosingEventArgs eventArgs)
    {
        if (_allowClose) return;
        eventArgs.Cancel = true;
        if (_closing) return;
        _closing = true;
        UpdateButtons();
        await Task.Yield();
        try
        {
            _buildCancellation?.Cancel();
            await _operation;
            if (HasEdits)
            {
                var answer = await Ui.ChooseAsync(this, "未保存修改", "仍有未保存的项目修改，是否保存后退出？",
                    ["保存并退出", "放弃并退出", "取消"], defaultChoice: 2);
                if (answer is 0 or 3) { _closing = false; UpdateButtons(); return; }
                if (answer == 1 && _activeProject is not null && _evaluation is not null)
                    _projectService.Save(_activeProject.FilePath, _evaluation.Configuration, _evaluation.Platform, _version.Text ?? "", _outputPath.Text ?? "");
            }
            await StopMcpAsync();
            _lifetime.Cancel();
            _logTimer.Stop();
            _lifetime.Dispose();
            _allowClose = true;
            Close();
        }
        catch (Exception exception) { _closing = false; UpdateButtons(); await Ui.ShowErrorAsync(this, exception); }
    }
}
