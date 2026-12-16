using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;

namespace DelphiBuilder;

internal static class Ui
{
    public const double BodyFontSize = 12;

    public static TKCode.Arc.Button Button(string text, string name, Action? click = null)
    {
        var button = new TKCode.Arc.Button
        {
            Content = text, Name = name, Variant = TKCode.Arc.ButtonVariant.Secondary
        };
        if (click is not null) button.Click += (_, _) => click();
        return button;
    }

    public static TKCode.Arc.Input Input(string name) => new() { Name = name };

    public static WrapPanel Toolbar(params Control[] controls)
    {
        var panel = new WrapPanel { ItemSpacing = 4, LineSpacing = 4 };
        foreach (var control in controls) panel.Children.Add(control);
        return panel;
    }

    public static WrapPanel CompactToolbar(params TKCode.Arc.Button[] buttons)
    {
        foreach (var button in buttons) button.Size = TKCode.Arc.ControlSize.Small;
        return Toolbar(buttons);
    }

    public static TextBlock Heading(string text) => new()
    {
        Text = text, FontSize = 14, FontWeight = FontWeight.SemiBold
    };

    public static Window Dialog(string title, string name, Control content, double width, double height = double.NaN)
    {
        var dialog = new Window
        {
            Title = title, Name = name, Content = content, Width = width, Height = height,
            SizeToContent = double.IsNaN(height) ? SizeToContent.Height : SizeToContent.Manual,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, CanResize = false, CanMinimize = false, CanMaximize = false
        };
        dialog.KeyDown += (_, args) =>
        {
            if (args.Key != Key.Escape) return;
            args.Handled = true;
            dialog.Close();
        };
        return dialog;
    }

    public static Task ShowErrorAsync(Window owner, Exception exception) =>
        MessageAsync(owner, "操作失败", exception.Message);

    public static Task MessageAsync(Window owner, string title, string text) =>
        ChooseAsync(owner, title, text, ["确定"], defaultChoice: 0);

    public static async Task<bool> ConfirmAsync(Window owner, string title, string text,
        string accept = "确定", string cancel = "取消") =>
        await ChooseAsync(owner, title, text, [accept, cancel], defaultChoice: 1) == 1;

    // Zero is reserved for closing the window without choosing a button.
    public static Task<int> ChooseAsync(Window owner, string title, string text, string[] choices, int defaultChoice)
    {
        var message = new ScrollViewer
        {
            MaxHeight = 350,
            Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }
        };
        var body = new StackPanel { Margin = new Thickness(16), Spacing = 12, Children = { message } };
        var dialog = Dialog(title, "ChoiceDialog", body, 480);
        var actions = new StackPanel { Spacing = 8, Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        for (var index = 0; index < choices.Length; index++)
        {
            var result = index + 1;
            var button = Button(choices[index], "Choice" + result, () => dialog.Close(result));
            button.IsDefault = index == defaultChoice;
            if (button.IsDefault) dialog.Opened += (_, _) => button.Focus();
            actions.Children.Add(button);
        }
        body.Children.Add(actions);
        return dialog.ShowDialog<int>(owner);
    }

    public static async Task<string?> PickFolderAsync(Window owner, string title, string? startPath = null)
    {
        var options = new FolderPickerOpenOptions { Title = title };
        if (startPath is not null && Directory.Exists(startPath))
            options.SuggestedStartLocation = await owner.StorageProvider.TryGetFolderFromPathAsync(startPath);
        var folders = await owner.StorageProvider.OpenFolderPickerAsync(options);
        return folders.FirstOrDefault()?.TryGetLocalPath();
    }

    public static Task<string?> PromptAsync(Window owner, string title, string label, string initialValue = "")
    {
        var field = Input("PromptValue");
        field.Label = label;
        field.Text = initialValue;
        var body = new StackPanel { Margin = new Thickness(16), Spacing = 12, Children = { field } };
        var dialog = Dialog(title, "TextPrompt", body, 440);
        var ok = Button("确定", "PromptOk", () =>
        {
            if (field.Text?.Trim() is { Length: > 0 } value) dialog.Close(value);
            else field.Focus();
        });
        ok.IsDefault = true;
        body.Children.Add(Toolbar(ok, Button("取消", "PromptCancel", dialog.Close)));
        dialog.Opened += (_, _) => { field.Focus(); field.SelectAll(); };
        return dialog.ShowDialog<string?>(owner);
    }
}
