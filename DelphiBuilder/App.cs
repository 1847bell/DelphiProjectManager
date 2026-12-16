using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

namespace DelphiBuilder;

internal sealed class App(AppStore store) : Application
{
    public override void Initialize()
    {
        Resources["ControlContentThemeFontSize"] = Ui.BodyFontSize;
        Resources["TabItemHeaderFontSize"] = Ui.BodyFontSize;
        Styles.Add(new FluentTheme { DensityStyle = DensityStyle.Compact });
        Styles.Add(new StyleInclude(new Uri("avares://DelphiBuilder/"))
        {
            Source = new Uri("avares://Avalonia.Controls.DataGrid/Themes/Fluent.xaml")
        });
        Styles.Add(new Style(selector => selector.Is<Window>())
        {
            Setters = { new Setter(Window.FontSizeProperty, Ui.BodyFontSize) }
        });
        Styles.Add(new Style(selector => selector.OfType<DataGrid>())
        {
            Setters =
            {
                new Setter(DataGrid.RowHeightProperty, 24d),
                new Setter(DataGrid.ColumnHeaderHeightProperty, 26d)
            }
        });
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainForm(store);
            desktop.MainWindow = window;
            Dispatcher.UIThread.UnhandledException += async (_, args) =>
            {
                args.Handled = true;
                await Ui.ShowErrorAsync(window, args.Exception);
            };
        }
        base.OnFrameworkInitializationCompleted();
    }
}
