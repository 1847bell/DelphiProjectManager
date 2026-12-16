using System.Text.Json;
using Avalonia;
using Avalonia.Controls;

namespace DelphiBuilder;

public sealed partial class MainForm
{
    private const string LayoutStateKey = "windowLayout";
    private Grid _workspaceSplit = null!;
    private Grid _detailsSplit = null!;
    private Grid _favoritesSplit = null!;
    private PixelPoint _normalPosition;
    private Size _normalSize;

    private sealed class WindowLayout
    {
        public int Left { get; set; }
        public int Top { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
        public int Dpi { get; set; }
        public int MonitorLeft { get; set; }
        public int MonitorTop { get; set; }
        public bool Maximized { get; set; }
        public double WorkspaceRatio { get; set; }
        public double MiddleRatio { get; set; }
        public double FavoritesRatio { get; set; }
        public int[] ProjectColumnWidths { get; set; } = [];
    }

    private void RestoreWindowLayout()
    {
        WindowLayout? saved = null;
        if (_store.GetState(LayoutStateKey) is { } json)
        {
            try { saved = JsonSerializer.Deserialize<WindowLayout>(json); }
            catch (JsonException) { }
        }
        if (saved is not { Width: > 0, Height: > 0, Dpi: > 0 }) saved = null;
        var screen = saved is null ? Screens.Primary : Screens.ScreenFromPoint(new PixelPoint(saved.Left, saved.Top)) ?? Screens.Primary;
        if (screen is not null)
        {
            var area = screen.WorkingArea;
            var scale = screen.Scaling;
            MinWidth = Math.Min(MinWidth, area.Width / scale);
            MinHeight = Math.Min(MinHeight, area.Height / scale);
            Width = Math.Clamp(saved is null ? Width : saved.Width * 96d / saved.Dpi, MinWidth, area.Width / scale);
            Height = Math.Clamp(saved is null ? Height : saved.Height * 96d / saved.Dpi, MinHeight, area.Height / scale);
            var left = saved is null ? (area.Width - Width * scale) / 2 : (saved.Left - (double)saved.MonitorLeft) * scale * 96 / saved.Dpi;
            var top = saved is null ? (area.Height - Height * scale) / 2 : (saved.Top - (double)saved.MonitorTop) * scale * 96 / saved.Dpi;
            Position = new PixelPoint(area.X + (int)Math.Clamp(left, 0, Math.Max(0, area.Width - Width * scale)),
                area.Y + (int)Math.Clamp(top, 0, Math.Max(0, area.Height - Height * scale)));
        }
        _normalPosition = Position;
        _normalSize = new Size(Width, Height);
        if (saved is not null)
        {
            SetSplitRatio(_workspaceSplit, saved.WorkspaceRatio);
            SetSplitRatio(_detailsSplit, saved.MiddleRatio);
            SetSplitRatio(_favoritesSplit, saved.FavoritesRatio);
            var widths = saved.ProjectColumnWidths ?? [];
            for (var index = 0; index < Math.Min(widths.Length, _projects.Columns.Count); index++)
                if (widths[index] > 0)
                    _projects.Columns[index].Width = new DataGridLength(Math.Clamp(widths[index] * 96d / saved.Dpi, 24, 65535));
            if (saved.Maximized) WindowState = WindowState.Maximized;
        }
        PositionChanged += (_, _) => TrackWindowBounds();
        SizeChanged += (_, _) => TrackWindowBounds();
    }

    private void TrackWindowBounds()
    {
        if (WindowState != WindowState.Normal || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
        _normalPosition = Position;
        _normalSize = ClientSize;
    }

    private Task SaveLayoutAsync()
    {
        TrackWindowBounds();
        var screen = Screens.ScreenFromPoint(_normalPosition) ?? Screens.Primary;
        var scale = screen?.Scaling ?? 1;
        var layout = new WindowLayout
        {
            Left = _normalPosition.X, Top = _normalPosition.Y,
            Width = (int)Math.Round(_normalSize.Width * scale), Height = (int)Math.Round(_normalSize.Height * scale),
            Dpi = (int)Math.Round(96 * scale), MonitorLeft = screen?.WorkingArea.X ?? 0, MonitorTop = screen?.WorkingArea.Y ?? 0,
            Maximized = WindowState == WindowState.Maximized,
            WorkspaceRatio = SplitRatio(_workspaceSplit), MiddleRatio = SplitRatio(_detailsSplit), FavoritesRatio = SplitRatio(_favoritesSplit),
            ProjectColumnWidths = _projects.Columns.Select(column => (int)Math.Round(column.ActualWidth * scale)).ToArray()
        };
        _store.SetState(LayoutStateKey, JsonSerializer.Serialize(layout));
        _status.Text = "布局已保存，下次启动将恢复窗口大小、分栏和项目列宽。";
        return Task.CompletedTask;
    }

    private static Grid Split(Control first, Control second, double ratio, int firstMin, int secondMin, bool vertical = false)
    {
        const int thickness = 6;
        var split = new Grid();
        var splitter = new GridSplitter();
        if (vertical)
        {
            split.RowDefinitions.Add(new RowDefinition { MinHeight = firstMin });
            split.RowDefinitions.Add(new RowDefinition(thickness, GridUnitType.Pixel));
            split.RowDefinitions.Add(new RowDefinition { MinHeight = secondMin });
            splitter.ResizeDirection = GridResizeDirection.Rows;
            Grid.SetRow(splitter, 1);
            Grid.SetRow(second, 2);
        }
        else
        {
            split.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = firstMin });
            split.ColumnDefinitions.Add(new ColumnDefinition(thickness, GridUnitType.Pixel));
            split.ColumnDefinitions.Add(new ColumnDefinition { MinWidth = secondMin });
            splitter.ResizeDirection = GridResizeDirection.Columns;
            Grid.SetColumn(splitter, 1);
            Grid.SetColumn(second, 2);
        }
        SetSplitRatio(split, ratio);
        split.Children.Add(first);
        split.Children.Add(second);
        split.Children.Add(splitter);
        return split;
    }

    private static double SplitRatio(Grid split)
    {
        if (split.ColumnDefinitions.Count > 0)
        {
            var first = split.ColumnDefinitions[0].ActualWidth;
            return first / Math.Max(1, first + split.ColumnDefinitions[2].ActualWidth);
        }
        var top = split.RowDefinitions[0].ActualHeight;
        return top / Math.Max(1, top + split.RowDefinitions[2].ActualHeight);
    }

    private static void SetSplitRatio(Grid split, double ratio)
    {
        if (!double.IsFinite(ratio) || ratio is <= 0 or >= 1) return;
        var first = new GridLength(ratio, GridUnitType.Star);
        var second = new GridLength(1 - ratio, GridUnitType.Star);
        if (split.ColumnDefinitions.Count > 0)
        {
            split.ColumnDefinitions[0].Width = first;
            split.ColumnDefinitions[2].Width = second;
        }
        else
        {
            split.RowDefinitions[0].Height = first;
            split.RowDefinitions[2].Height = second;
        }
    }
}
