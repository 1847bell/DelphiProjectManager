using System.Collections.ObjectModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Checkbox = TKCode.Arc.Checkbox;
using Input = TKCode.Arc.Input;
using NumberField = TKCode.Arc.NumberField;
using Select = TKCode.Arc.Select;
using Textarea = TKCode.Arc.Textarea;

namespace DelphiBuilder;

public sealed class SettingsForm : Window
{
    private readonly Input _compiler32 = new() { Name = "Compiler32Path" };
    private readonly Input _compiler64 = new() { Name = "Compiler64Path" };
    private readonly Input _rsvars = new() { Name = "RsVarsPath" };
    private readonly Input _brcc = new() { Name = "ResourceCompilerPath" };
    private readonly Checkbox _resources = new() { Content = "编译资源并同步项目版本信息", Name = "ResourceBuild" };
    private readonly NumberField _history = new() { Minimum = 1, Maximum = 15, Width = 100, Name = "OutputHistoryLimit", HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Select _encoding = new() { Width = 200, Name = "OutputEncoding", HorizontalAlignment = HorizontalAlignment.Left };
    private readonly Textarea _arguments = MultilineBox("AdditionalArguments");
    private readonly DataGrid _environment = new()
    {
        Name = "EnvironmentVariables",
        AutoGenerateColumns = false,
        HeadersVisibility = DataGridHeadersVisibility.All,
        RowHeaderWidth = 28,
        RowHeight = double.NaN,
        SelectionMode = DataGridSelectionMode.Extended,
        ClipboardCopyMode = DataGridClipboardCopyMode.ExcludeHeader
    };
    private readonly ObservableCollection<EnvironmentRow> _variables = [];
    private readonly Checkbox _mcpEnabled = new() { Content = "启用 MCP", Name = "McpEnabled" };

    public SettingsForm(AppSettings settings)
    {
        Title = "设置 — Delphi 项目管理器";
        Name = "SettingsForm";
        Width = 850;
        Height = 660;
        MinWidth = 720;
        MinHeight = 570;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        CanMinimize = CanMaximize = false;
        ShowInTaskbar = false;
        _compiler32.Text = settings.CompilerPath32;
        _compiler64.Text = settings.CompilerPath64;
        _rsvars.Text = settings.RsVarsPath;
        _brcc.Text = settings.ResourceCompilerPath;
        _resources.IsChecked = settings.ResourceBuild;
        _mcpEnabled.IsChecked = settings.McpEnabled;
        _history.Value = Math.Clamp(settings.OutputPathHistoryLimit, 1, 15);
        _encoding.ItemsSource = new[] { "系统 ANSI 代码页", "简体中文 CP936", "UTF-8" };
        _encoding.SelectedIndex = settings.OutputEncoding switch { "cp936" => 1, "utf8" => 2, _ => 0 };
        _arguments.Text = string.Join(Environment.NewLine, settings.AdditionalArguments);
        foreach (var (key, value) in settings.Environment)
            _variables.Add(new EnvironmentRow(key, value));

        var tabs = new TabControl
        {
            Name = "SettingsTabs",
            Items = { CreateCompilerTab(), CreateOptionsTab(), CreateEnvironmentTab(), CreateMcpTab() },
            SelectedIndex = 0
        };
        var save = Ui.Button("保存设置", "SaveSettings", async () => await SaveAsync());
        save.IsDefault = true;
        var cancel = Ui.Button("取消", "CancelSettings", () => Close());
        cancel.IsCancel = true;
        var footer = Ui.Toolbar(cancel, save);
        footer.HorizontalAlignment = HorizontalAlignment.Right;
        var root = new Grid { RowDefinitions = new RowDefinitions("*,Auto"), Margin = new Thickness(8), RowSpacing = 6 };
        root.Children.Add(tabs);
        Grid.SetRow(footer, 1);
        root.Children.Add(footer);
        Content = root;
    }

    private TabItem CreateCompilerTab()
    {
        var table = SettingsGrid("Auto,Auto,Auto,Auto,Auto,Auto");
        AddRow(table, 0, "Delphi 版本", Label("Delphi XE7 / BDS 15.0"));
        AddRow(table, 1, "Win32 编译器", WithBrowse(_compiler32, "DCC32.exe", "DCC32.exe", "可执行文件", "*.exe"));
        AddRow(table, 2, "Win64 编译器", WithBrowse(_compiler64, "DCC64.exe", "DCC64.exe", "可执行文件", "*.exe"));
        AddRow(table, 3, "环境脚本", WithBrowse(_rsvars, "环境脚本", "rsvars.bat", "批处理文件", "*.bat"));
        AddRow(table, 4, "资源编译器", WithBrowse(_brcc, "资源编译器", "brcc32.exe", "可执行文件", "*.exe"));
        var note = Label("路径留空时尝试从 BDS 环境、注册表和标准安装位置发现。\n非标准安装建议显式选择 DCC32.exe；Win64 需要实际可用的 DCC64.exe。\n仅支持并验证 XE7；本程序调用 DCC，不执行 MSBuild targets 或编译前后事件。\n\n设置和工作区保存在程序目录中的 delphi-builder.db。");
        note.Margin = new Thickness(0, 6, 0, 0);
        Grid.SetRow(note, 5);
        Grid.SetColumnSpan(note, 2);
        table.Children.Add(note);
        return new TabItem { Header = "编译器", Content = table };
    }

    private TabItem CreateOptionsTab()
    {
        var table = SettingsGrid("Auto,Auto,Auto,Auto,*");
        AddRow(table, 0, "项目资源", _resources);
        AddRow(table, 1, "输出路径历史数量", _history);
        AddRow(table, 2, "编译输出编码", _encoding);
        AddRow(table, 3, "额外 DCC 参数", Label("每行一个完整参数，不按空格拆分；主源文件由程序自动添加。"));
        Grid.SetRow(_arguments, 4);
        Grid.SetColumnSpan(_arguments, 2);
        table.Children.Add(_arguments);
        return new TabItem { Header = "编译选项", Content = table };
    }

    private TabItem CreateEnvironmentTab()
    {
        var variableColumn = new DataGridTextColumn
        {
            Header = "变量名",
            Binding = new ReflectionBinding(nameof(EnvironmentRow.Variable)) { Mode = BindingMode.TwoWay },
            FontSize = Ui.BodyFontSize,
            Width = new DataGridLength(1, DataGridLengthUnitType.Star)
        };
        _environment.Columns.Add(variableColumn);
        _environment.Columns.Add(new DataGridTextColumn
        {
            Header = "值",
            Binding = new ReflectionBinding(nameof(EnvironmentRow.Value)) { Mode = BindingMode.TwoWay },
            FontSize = Ui.BodyFontSize,
            Width = new DataGridLength(1, DataGridLengthUnitType.Star)
        });
        _environment.ItemsSource = _variables;
        _environment.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Delete || _environment.SelectedItems.Count == 0)
                return;
            if (e.Source is Visual source && (source is TextBox || source.FindAncestorOfType<TextBox>() is not null))
                return;
            RemoveEnvironmentRows();
            e.Handled = true;
        }, RoutingStrategies.Tunnel);

        var add = Ui.Button("新增变量", "AddEnvironmentVariable", () =>
        {
            if (!_environment.CommitEdit()) return;
            var row = new EnvironmentRow("", "");
            _variables.Add(row);
            Dispatcher.UIThread.Post(() =>
            {
                _environment.ScrollIntoView(row, variableColumn);
                _environment.SelectedItem = row;
                _environment.CurrentColumn = variableColumn;
                _environment.Focus();
                _environment.BeginEdit();
            }, DispatcherPriority.Background);
        });
        var remove = Ui.Button("删除选中变量", "RemoveEnvironmentVariable", RemoveEnvironmentRows);
        remove.IsEnabled = false;
        _environment.SelectionChanged += (_, _) => remove.IsEnabled = _environment.SelectedItems.Count > 0;
        var table = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*"), Margin = new Thickness(6), RowSpacing = 4 };
        var toolbar = Ui.Toolbar(add, remove);
        Grid.SetRow(toolbar, 1);
        Grid.SetRow(_environment, 2);
        table.Children.Add(Label("在 BDS 环境之后覆盖变量。选中行后可按 Delete 删除。变量值按原样保存。"));
        table.Children.Add(toolbar);
        table.Children.Add(_environment);
        return new TabItem { Header = "环境变量", Content = table };
    }

    private void RemoveEnvironmentRows()
    {
        var selected = _environment.SelectedItems.Cast<EnvironmentRow>().ToArray();
        _environment.CancelEdit();
        foreach (var row in selected)
            _variables.Remove(row);
    }

    private TabItem CreateMcpTab()
    {
        var table = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*,Auto"), Margin = new Thickness(6), RowSpacing = 4 };
        var note = Label("默认关闭，保存设置后生效。启用后，AI 可查询已登记项目并编译。\n使用标准 stdio MCP，仅当前 Windows 用户可连接，不开放网络端口。\n请保持主窗口运行；编译使用已保存的项目设置，存在未保存编辑时拒绝编译。\nAI 与界面共用编译日志和取消按钮。仅连接可信的 AI 客户端。\n\n将以下配置合并到 AI 客户端的 MCP 配置中：");
        var configuration = MultilineBox("McpClientConfiguration");
        configuration.IsReadOnly = true;
        configuration.Text = McpServer.CreateClientConfiguration(Path.Combine(AppContext.BaseDirectory, "DelphiBuilder.exe"));
        var copy = Ui.Button("复制 MCP 配置", "CopyMcpConfiguration", async () =>
        {
            try
            {
                if (Clipboard is not { } clipboard)
                    throw new InvalidOperationException("无法访问系统剪贴板。");
                await clipboard.SetTextAsync(configuration.Text ?? "");
            }
            catch (Exception exception) { await Ui.ShowErrorAsync(this, exception); }
        });
        var toolbar = Ui.Toolbar(copy);
        Grid.SetRow(note, 1);
        Grid.SetRow(configuration, 2);
        Grid.SetRow(toolbar, 3);
        table.Children.Add(_mcpEnabled);
        table.Children.Add(note);
        table.Children.Add(configuration);
        table.Children.Add(toolbar);
        return new TabItem { Header = "MCP", Content = table };
    }

    private static Textarea MultilineBox(string name)
    {
        var box = new Textarea { Name = name, AcceptsReturn = true, TextWrapping = TextWrapping.NoWrap, IsResizable = false };
        ScrollViewer.SetHorizontalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        return box;
    }

    private Control WithBrowse(TextBox box, string title, string pattern, string fileType, string extensionPattern)
    {
        var panel = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 8 };
        var browse = Ui.Button("浏览…", box.Name + "Browse", async () =>
        {
            try
            {
                var path = box.Text?.Trim();
                var directory = Path.GetDirectoryName(path);
                using var folder = Directory.Exists(directory) ? await StorageProvider.TryGetFolderFromPathAsync(directory!) : null;
                var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
                {
                    SuggestedStartLocation = folder,
                    SuggestedFileName = Path.GetFileName(path),
                    FileTypeFilter =
                    [
                        new FilePickerFileType(title) { Patterns = [pattern] },
                        new FilePickerFileType(fileType) { Patterns = [extensionPattern] },
                        FilePickerFileTypes.All
                    ]
                });
                if (files.Count > 0)
                {
                    using var file = files[0];
                    if (file.TryGetLocalPath() is not { } selectedPath)
                        throw new InvalidOperationException("无法获取所选文件的本地路径。");
                    box.Text = selectedPath;
                }
            }
            catch (Exception exception) { await Ui.ShowErrorAsync(this, exception); }
        });
        Grid.SetColumn(browse, 1);
        panel.Children.Add(box);
        panel.Children.Add(browse);
        return panel;
    }

    private static Grid SettingsGrid(string rows) => new()
    {
        ColumnDefinitions = new ColumnDefinitions("150,*"), RowDefinitions = new RowDefinitions(rows),
        Margin = new Thickness(6), RowSpacing = 4, ColumnSpacing = 8
    };

    private static TextBlock Label(string text) => new()
    {
        Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center
    };

    private static void AddRow(Grid table, int row, string label, Control field)
    {
        var caption = Label(label);
        Grid.SetRow(caption, row);
        Grid.SetRow(field, row);
        Grid.SetColumn(field, 1);
        table.Children.Add(caption);
        table.Children.Add(field);
    }

    private async Task SaveAsync()
    {
        try
        {
            if (!_environment.CommitEdit()) return;
            var compiler32 = ValidatePath(_compiler32);
            var compiler64 = ValidatePath(_compiler64);
            var rsvars = ValidatePath(_rsvars);
            var brcc = ValidatePath(_brcc);
            var variables = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in _variables)
            {
                var key = row.Variable.Trim();
                var value = row.Value;
                if (key.Length == 0 && value.Length == 0) continue;
                if (key.Length == 0 || key.IndexOfAny(['=', '\0', '\r', '\n']) >= 0 || value.Contains('\0'))
                    throw new InvalidOperationException("环境变量名不能为空，也不能包含等号或换行；值不能包含空字符。");
                if (!variables.TryAdd(key, value)) throw new InvalidOperationException($"环境变量重复：{key}");
            }
            Close(new AppSettings
            {
                DelphiVersion = "XE7", CompilerPath32 = compiler32, CompilerPath64 = compiler64,
                RsVarsPath = rsvars, ResourceCompilerPath = brcc, ResourceBuild = _resources.IsChecked == true,
                OutputPathHistoryLimit = (int)_history.Value,
                McpEnabled = _mcpEnabled.IsChecked == true,
                OutputEncoding = _encoding.SelectedIndex switch { 1 => "cp936", 2 => "utf8", _ => "system" },
                AdditionalArguments = (_arguments.Text ?? "").Split(['\r', '\n']).Where(line => !string.IsNullOrWhiteSpace(line)).ToList(),
                Environment = variables
            });
        }
        catch (Exception exception) { await Ui.ShowErrorAsync(this, exception); }
    }

    private static string ValidatePath(TextBox box)
    {
        var path = box.Text?.Trim() ?? "";
        if (path.Length > 0 && !File.Exists(path))
            throw new InvalidOperationException($"文件不存在：{path}");
        return path;
    }

    private sealed class EnvironmentRow(string variable, string value)
    {
        public string Variable { get; set; } = variable;
        public string Value { get; set; } = value;
    }
}
