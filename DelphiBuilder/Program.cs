using System.Text;
using System.Runtime.InteropServices;
using Avalonia;
using TKCode.Arc;

namespace DelphiBuilder;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--mcp"])
            return McpServer.RunStdioAsync().GetAwaiter().GetResult();
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        try
        {
            using var store = new AppStore(Path.Combine(AppContext.BaseDirectory, "delphi-builder.db"));
            return AppBuilder.Configure(() => new App(store))
                .UsePlatformDetect()
                .UseArc(arc => arc.UseArcControls().WithTheme(theme => theme.Appearance(ArcAppearance.System)
                    .Compact().Token("TypeSM", "12").Token("TypeBase", "13")))
                .StartWithClassicDesktopLifetime(args);
        }
        catch (Exception exception)
        {
            MessageBoxW(0, $"无法启动程序：{exception.Message}\n\n数据库存储在程序目录。请将程序放到当前用户可写的目录。",
                "Delphi 项目管理器", 0x10);
        }
        return 1;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(nint owner, string text, string caption, uint type);
}
