namespace DelphiBuilder;

public sealed partial class MainForm
{
    private readonly ListView _gitFiles = new()
    {
        Dock = DockStyle.Fill, Name = "GitChangedFiles", View = View.Details, HeaderStyle = ColumnHeaderStyle.Nonclickable,
        BorderStyle = BorderStyle.FixedSingle, FullRowSelect = true, MultiSelect = false, HideSelection = false, ShowItemToolTips = true
    };

    private Control CreateGitChangesPanel()
    {
        var columns = Ui.Table(2);
        columns.Padding = columns.Margin = Padding.Empty;
        columns.ColumnStyles[0].Width = 47;
        columns.ColumnStyles[1].Width = 53;
        columns.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        columns.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        columns.Controls.Add(Ui.Heading("分支"), 0, 0);
        columns.Controls.Add(Ui.Heading("当前未提交文件列表"), 1, 0);
        columns.Controls.Add(_gitBranches, 0, 1);
        columns.Controls.Add(_gitFiles, 1, 1);

        _gitFiles.Columns.Add("状态");
        _gitFiles.Columns.Add("文件");
        _gitFiles.ClientSizeChanged += (_, _) => SizeGitFileColumns();
        _gitFiles.DpiChangedAfterParent += (_, _) => SizeGitFileColumns();
        SizeGitFileColumns();
        var menu = new ContextMenuStrip { Name = "GitFileActions", Font = Font };
        var discard = menu.Items.Add("放弃更改");
        discard.Name = "GitDiscardFile";
        discard.Click += (_, _) =>
        {
            if (_gitFiles.SelectedItems.Count == 1 && _gitFiles.SelectedItems[0].Tag is GitChange change)
                Run(() => DiscardGitFileAsync(change));
        };
        _gitFiles.MouseClick += (_, args) =>
        {
            if (args.Button != MouseButtons.Right || _gitFiles.GetItemAt(args.X, args.Y) is not { } item) return;
            item.Selected = item.Focused = true;
            menu.Show(_gitFiles, args.Location);
        };
        _gitFiles.Disposed += (_, _) => menu.Dispose();
        return columns;
    }

    private void SizeGitFileColumns()
    {
        var status = _gitFiles.LogicalToDeviceUnits(56);
        _gitFiles.Columns[0].Width = status;
        _gitFiles.Columns[1].Width = Math.Max(0, _gitFiles.ClientSize.Width - status - _gitFiles.LogicalToDeviceUnits(20));
    }

    private void FillGitFiles(GitChanges changes, string? selectedPath)
    {
        _gitFiles.BeginUpdate();
        try
        {
            foreach (var change in changes.Files)
            {
                var label = change.OriginalPath is { } original ? $"{original} → {change.Path}" : change.Path;
                var item = new ListViewItem([$"{change.Index}{change.Worktree}", label]) { Tag = change, ToolTipText = label };
                _gitFiles.Items.Add(item);
                if (change.Path == selectedPath) item.Selected = true;
            }
        }
        finally { _gitFiles.EndUpdate(); }
    }

    private async Task DiscardGitFileAsync(GitChange change)
    {
        if (_workspace is not { } workspace || _git is not { } git || !await ConfirmEditsAsync()) return;
        if (!ConfirmGitDiscard(change.OriginalPath is { } original ? $"{original} → {change.Path}" : change.Path)) return;
        try { await git.DiscardAsync(_gitCurrent?.Name, [change], all: false); }
        finally { await RescanWorkspaceAsync(workspace); }
        _status.Text = "Git · 已放弃文件更改";
    }

    private bool ConfirmGitDiscard(string scope) => MessageBox.Show(this,
        $"确认放弃更改？此功能无法回退。\n\n{scope}", "放弃更改", MessageBoxButtons.YesNo,
        MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
}
