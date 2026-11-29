using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class MainForm : Form
{
    private readonly DataFolderSettings settings;
    private readonly Control[] operationControls;
    private readonly Timer statusTimer;
    private readonly ToolTip pathTip = new ToolTip();
    private BackupService service;
    private TextBox archivePath;
    private TextBox dataPath;
    private PaletteButton resetLocation;
    private Surface processBadge;
    private Label vrcxStatus;
    private Label status;
    private LinkLabel openLocation;
    private ProgressBar progress;
    private bool busy;
    private string resultFolder;

    public MainForm(DataFolderSettings settings)
    {
        this.settings = settings;
        service = settings.Load();
        Text = "VRCX 备份助手";
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(832, 546);
        MinimumSize = new Size(775, 565);
        AutoScaleMode = AutoScaleMode.Dpi;
        BackColor = Palette.Canvas;
        ForeColor = Palette.Ink;
        Font = new Font("Microsoft YaHei UI", 10F);

        var layout = Stack(64, 83, -1, 79);
        layout.Padding = new Padding(26, 17, 26, 16);
        var location = BuildLocation();
        var work = Columns(-35, -65);
        work.Controls.Add(BuildBackup(), 0, 0);
        work.Controls.Add(BuildRestore(), 1, 0);
        operationControls = new Control[] { location, work };

        layout.Controls.Add(BuildHeader(), 0, 0);
        layout.Controls.Add(location, 0, 1);
        layout.Controls.Add(work, 0, 2);
        layout.Controls.Add(BuildStatus(), 0, 3);
        Controls.Add(layout);
        RegisterDropTarget(this);
        RegisterDropTarget(layout);
        RegisterDropTarget(work);
        ShowLocation();

        statusTimer = new Timer { Interval = 1500 };
        statusTimer.Tick += (sender, args) => RefreshProcessStatus();
        RefreshProcessStatus();
        statusTimer.Start();
        FormClosed += (sender, args) =>
        {
            statusTimer.Dispose();
            pathTip.Dispose();
        };
    }

    private Control BuildHeader()
    {
        var header = Columns(58, -100, 144);
        var icon = new Surface(Palette.Accent, Color.Transparent, 13)
        {
            Width = 46, Height = 46, Anchor = AnchorStyles.Left, Margin = Padding.Empty
        };
        icon.Controls.Add(new TransferGlyph(true) { ForeColor = Palette.White });
        header.Controls.Add(icon, 0, 0);
        header.Controls.Add(Caption("VRCX 备份助手", 22F, Palette.Ink, FontStyle.Bold), 1, 0);

        processBadge = new Surface(Palette.AccentWash, Color.Transparent, 14)
        {
            Width = 140, Height = 34, Anchor = AnchorStyles.Right, Margin = Padding.Empty,
            Padding = new Padding(4)
        };
        vrcxStatus = Caption("", 9.5F, Palette.Accent);
        vrcxStatus.TextAlign = ContentAlignment.MiddleCenter;
        processBadge.Controls.Add(vrcxStatus);
        header.Controls.Add(processBadge, 2, 0);
        return header;
    }

    private Control BuildLocation()
    {
        var card = Card(new Padding(0, 0, 0, 13), new Padding(15, 8, 13, 8));
        var grid = Columns(-100, 106, 94);
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.Controls.Add(Caption("VRCX 数据目录", 9.5F, Palette.Muted, FontStyle.Bold), 0, 0);
        dataPath = PathInput("当前 VRCX 数据目录");
        dataPath.ReadOnly = true;
        dataPath.Margin = new Padding(0, 5, 12, 0);
        grid.Controls.Add(dataPath, 0, 1);

        var choose = new PaletteButton("更改目录…", false) { Margin = new Padding(3, 6, 3, 6) };
        choose.Click += (sender, args) => ChooseDataFolder();
        grid.Controls.Add(choose, 1, 0);
        grid.SetRowSpan(choose, 2);
        resetLocation = new PaletteButton("恢复默认", false) { Margin = new Padding(3, 6, 0, 6) };
        resetLocation.Click += (sender, args) => ApplyLocation(settings.Reset);
        grid.Controls.Add(resetLocation, 2, 0);
        grid.SetRowSpan(resetLocation, 2);
        card.Controls.Add(grid);
        return card;
    }

    private Control BuildBackup()
    {
        var card = Card(new Padding(0, 0, 7, 0), new Padding(17, 13, 17, 15));
        var stack = Stack(36, 47, -1, 43, 42);
        stack.Controls.Add(Caption("备份数据", 15F, Palette.Ink, FontStyle.Bold), 0, 0);
        var details = Caption("生成带日期的 ZIP 备份。", 10F, Palette.Muted);
        details.TextAlign = ContentAlignment.TopLeft;
        details.Padding = new Padding(0, 7, 0, 0);
        stack.Controls.Add(details, 0, 1);
        var destination = new Surface(Palette.Canvas, Color.Transparent, 9)
        {
            Dock = DockStyle.Top, Height = 39, Margin = new Padding(0, 0, 0, 7), Padding = new Padding(9, 3, 9, 3)
        };
        destination.Controls.Add(Caption("默认保存到数据目录的上一级", 9F, Palette.Muted));
        stack.Controls.Add(destination, 0, 2);

        var backup = new PaletteButton("立即备份", true);
        backup.Click += async (sender, args) => await StartBackup(service.DefaultBackupFolder);
        stack.Controls.Add(backup, 0, 3);
        var choose = new PaletteButton("选择保存位置…", false) { Margin = new Padding(0, 7, 0, 0) };
        choose.Click += async (sender, args) => await ChooseBackupFolder();
        stack.Controls.Add(choose, 0, 4);
        card.Controls.Add(stack);
        return card;
    }

    private Control BuildRestore()
    {
        var card = Card(new Padding(7, 0, 0, 0), new Padding(17, 13, 17, 15));
        var stack = Stack(36, -1, 44, 43);
        stack.Controls.Add(Caption("还原备份", 15F, Palette.Ink, FontStyle.Bold), 0, 0);
        RegisterDropTarget(card);
        RegisterDropTarget(stack);

        var drop = new Surface(Palette.AccentWash, Palette.DropEdge, 11, true)
        {
            Dock = DockStyle.Fill, Margin = new Padding(0, 5, 0, 7), Padding = new Padding(8, 6, 8, 6)
        };
        var center = Stack(-1, 30, 22, 19, -1);
        var glyph = new TransferGlyph(false) { ForeColor = Palette.Accent };
        var title = Caption("拖入 ZIP 或 RAR", 12F, Palette.Accent, FontStyle.Bold);
        var description = Caption("覆盖前检查文件与数据时间", 9F, Palette.Muted);
        title.TextAlign = description.TextAlign = ContentAlignment.MiddleCenter;
        center.Controls.Add(glyph, 0, 1);
        center.Controls.Add(title, 0, 2);
        center.Controls.Add(description, 0, 3);
        drop.Controls.Add(center);
        stack.Controls.Add(drop, 0, 1);
        foreach (Control target in new Control[] { drop, center, glyph, title, description })
        {
            RegisterDropTarget(target);
            target.DragEnter += (sender, args) =>
            {
                if (args.Effect == DragDropEffects.Copy)
                    drop.Fill = Color.FromArgb(214, 240, 234);
            };
            target.DragLeave += (sender, args) => drop.Fill = Palette.AccentWash;
            target.DragDrop += (sender, args) => drop.Fill = Palette.AccentWash;
        }

        var picker = Columns(-100, 91);
        picker.RowCount = 1;
        picker.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var input = new Surface(Palette.White, Palette.Hairline, 7)
        {
            Dock = DockStyle.Fill, Margin = new Padding(0, 2, 7, 7), Padding = new Padding(9, 8, 7, 2)
        };
        archivePath = PathInput("压缩包路径");
        archivePath.KeyDown += async (sender, args) =>
        {
            if (args.KeyCode != Keys.Enter)
                return;
            args.SuppressKeyPress = true;
            await StartRestore(archivePath.Text);
        };
        archivePath.HandleCreated += (sender, args) => InputHint.Set(archivePath, "粘贴压缩包路径");
        input.Controls.Add(archivePath);
        picker.Controls.Add(input, 0, 0);
        var browse = new PaletteButton("浏览…", false) { Margin = new Padding(0, 2, 0, 7) };
        browse.Click += (sender, args) => ChooseArchive();
        picker.Controls.Add(browse, 1, 0);
        stack.Controls.Add(picker, 0, 2);

        var restore = new PaletteButton("还原备份", true);
        restore.Click += async (sender, args) => await StartRestore(archivePath.Text);
        stack.Controls.Add(restore, 0, 3);
        card.Controls.Add(stack);
        return card;
    }

    private Control BuildStatus()
    {
        var panel = Card(new Padding(0, 13, 0, 0), new Padding(12, 4, 12, 4));
        var grid = Columns(-100, 99);
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 4));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        progress = new ProgressBar
        {
            Dock = DockStyle.Fill, Margin = Padding.Empty, Style = ProgressBarStyle.Marquee, Visible = false
        };
        grid.Controls.Add(progress, 0, 0);
        grid.SetColumnSpan(progress, 2);
        status = Caption("等待备份或还原", 9F, Palette.Muted);
        status.UseMnemonic = false;
        grid.Controls.Add(status, 0, 1);
        openLocation = new LinkLabel
        {
            Text = "打开数据位置", LinkColor = Palette.Accent, ActiveLinkColor = Palette.AccentHover,
            VisitedLinkColor = Palette.Accent, Dock = DockStyle.Fill, Margin = new Padding(7, 0, 0, 0),
            TextAlign = ContentAlignment.MiddleRight, Font = new Font(Font.FontFamily, 9F)
        };
        openLocation.LinkClicked += (sender, args) => OpenResultFolder();
        grid.Controls.Add(openLocation, 1, 1);
        panel.Controls.Add(grid);
        return panel;
    }

    private void ChooseDataFolder()
    {
        using (var dialog = new FolderBrowserDialog
        {
            Description = "选择 VRCX 数据目录，或选择包含 VRCX 的 Roaming 文件夹。",
            SelectedPath = Directory.Exists(service.DataPath) ? service.DataPath : service.DefaultBackupFolder
        })
        {
            if (dialog.ShowDialog(this) == DialogResult.OK)
                ApplyLocation(() => settings.Select(dialog.SelectedPath));
        }
    }

    private void ApplyLocation(Func<BackupService> change)
    {
        try
        {
            service = change();
            ShowLocation();
            status.ForeColor = Palette.Accent;
            status.Text = "数据目录已切换";
        }
        catch (Exception error)
        {
            ShowError(error.Message);
        }
    }

    private void ShowLocation()
    {
        dataPath.Text = service.DataPath;
        dataPath.SelectionStart = 0;
        pathTip.SetToolTip(dataPath, service.DataPath);
        resetLocation.Enabled = !string.Equals(service.DataPath, settings.DefaultPath, StringComparison.OrdinalIgnoreCase);
        resultFolder = Directory.Exists(service.DataPath) ? service.DataPath : service.DefaultBackupFolder;
        openLocation.Text = "打开数据位置";
    }

    private async Task ChooseBackupFolder()
    {
        if (!CheckReady())
            return;
        using (var dialog = new FolderBrowserDialog
        {
            Description = "选择 ZIP 备份的保存位置（也可选 U 盘）。",
            SelectedPath = service.DefaultBackupFolder
        })
        {
            if (dialog.ShowDialog(this) == DialogResult.OK)
                await StartBackup(dialog.SelectedPath);
        }
    }

    private void ChooseArchive()
    {
        using (var dialog = new OpenFileDialog
        {
            Title = "选择 VRCX 备份包", Filter = "备份包 (*.zip;*.rar)|*.zip;*.rar",
            InitialDirectory = service.DefaultBackupFolder, CheckFileExists = true, RestoreDirectory = true
        })
        {
            if (dialog.ShowDialog(this) == DialogResult.OK)
                archivePath.Text = dialog.FileName;
        }
    }

    private Task StartBackup(string folder)
    {
        return RunOperationAsync(
            report => service.Backup(folder, report),
            output =>
            {
                status.Text = "备份完成" + Environment.NewLine + output;
                resultFolder = Path.GetDirectoryName(output);
                openLocation.Text = "打开备份位置";
            });
    }

    private Task StartRestore(string path)
    {
        return RunOperationAsync(
            report => service.Restore(path, report, ConfirmRestore),
            previous =>
            {
                status.Text = "还原完成" + Environment.NewLine + service.DataPath;
                if (previous != null)
                    status.Text += Environment.NewLine + "原数据保留在  " + previous;
                resultFolder = service.DataPath;
                openLocation.Text = "打开数据位置";
            });
    }

    private bool ConfirmRestore(string message)
    {
        return (DialogResult)Invoke(new Func<DialogResult>(() =>
        {
            using (var dialog = new RestoreConfirmation(message, service.DataPath))
                return dialog.ShowDialog(this);
        })) == DialogResult.Yes;
    }

    private async Task RunOperationAsync(Func<Action<string>, string> operation, Action<string> complete)
    {
        if (!CheckReady())
            return;
        busy = true;
        foreach (Control control in operationControls)
            control.Enabled = false;
        openLocation.Enabled = false;
        progress.Visible = true;
        status.ForeColor = Palette.Ink;
        status.Text = "正在准备…";
        var updates = new Progress<string>(message => { if (busy) status.Text = message; });
        try
        {
            IProgress<string> reporter = updates;
            string result = await Task.Run(() => operation(reporter.Report));
            status.ForeColor = Palette.Accent;
            complete(result);
        }
        catch (OperationCanceledException)
        {
            status.ForeColor = Palette.Muted;
            status.Text = "已取消还原。";
        }
        catch (Exception error)
        {
            ShowError(error.Message);
        }
        finally
        {
            busy = false;
            foreach (Control control in operationControls)
                control.Enabled = true;
            openLocation.Enabled = true;
            progress.Visible = false;
            RefreshProcessStatus();
        }
    }

    private bool CheckReady()
    {
        if (busy)
            return false;
        try
        {
            BackupService.EnsureVrcxClosed();
            return true;
        }
        catch (Exception error)
        {
            ShowError(error.Message);
            RefreshProcessStatus();
            return false;
        }
    }

    private void RefreshProcessStatus()
    {
        try
        {
            bool running = BackupService.IsVrcxRunning();
            ShowProcessStatus(running ? "VRCX 正在运行" : "VRCX 已退出", running);
        }
        catch
        {
            ShowProcessStatus("无法检查 VRCX", true);
        }
    }

    private void ShowProcessStatus(string text, bool warning)
    {
        string value = "●  " + text;
        if (vrcxStatus.Text == value)
            return;
        vrcxStatus.Text = value;
        vrcxStatus.ForeColor = warning ? Palette.Warning : Palette.Accent;
        processBadge.Fill = warning ? Palette.WarningWash : Palette.AccentWash;
    }

    private void RegisterDropTarget(Control control)
    {
        control.AllowDrop = true;
        control.DragEnter += (sender, args) =>
        {
            args.Effect = !busy && (args.AllowedEffect & DragDropEffects.Copy) != 0 &&
                DroppedFile(args) != null ? DragDropEffects.Copy : DragDropEffects.None;
        };
        control.DragDrop += async (sender, args) =>
        {
            string path = DroppedFile(args);
            if (busy || path == null)
                return;
            archivePath.Text = path;
            await StartRestore(path);
        };
    }

    private static string DroppedFile(DragEventArgs args)
    {
        if (args.Data == null || !args.Data.GetDataPresent(DataFormats.FileDrop))
            return null;
        var files = args.Data.GetData(DataFormats.FileDrop) as string[];
        return files != null && files.Length == 1 ? files[0] : null;
    }

    private void ShowError(string message)
    {
        status.ForeColor = Palette.Warning;
        status.Text = message;
    }

    private void OpenResultFolder()
    {
        try
        {
            using (Process.Start(new ProcessStartInfo(resultFolder) { UseShellExecute = true })) { }
        }
        catch (Exception error)
        {
            ShowError(error.Message);
        }
    }

    protected override void OnFormClosing(FormClosingEventArgs args)
    {
        if (busy && args.CloseReason == CloseReason.UserClosing)
            args.Cancel = true;
        base.OnFormClosing(args);
    }

    private static TableLayoutPanel Columns(params int[] widths)
    {
        var layout = new TableLayoutPanel
        {
            ColumnCount = widths.Length, Dock = DockStyle.Fill, BackColor = Color.Transparent, Margin = Padding.Empty
        };
        foreach (int width in widths)
            layout.ColumnStyles.Add(new ColumnStyle(width < 0 ? SizeType.Percent : SizeType.Absolute, Math.Abs(width)));
        return layout;
    }

    private static TableLayoutPanel Stack(params int[] heights)
    {
        var layout = Columns(-100);
        layout.RowCount = heights.Length;
        foreach (int height in heights)
            layout.RowStyles.Add(new RowStyle(height < 0 ? SizeType.Percent : SizeType.Absolute, height < 0 ? 100 : height));
        return layout;
    }

    private static Surface Card(Padding margin, Padding padding)
    {
        return new Surface(Palette.White, Palette.Hairline, 13)
        {
            Dock = DockStyle.Fill, Margin = margin, Padding = padding
        };
    }

    private Label Caption(string text, float size, Color color, FontStyle style = FontStyle.Regular)
    {
        return new Label
        {
            Text = text, Font = new Font(Font.FontFamily, size, style), ForeColor = color,
            Dock = DockStyle.Fill, Margin = Padding.Empty, TextAlign = ContentAlignment.MiddleLeft
        };
    }

    private static TextBox PathInput(string name)
    {
        return new TextBox
        {
            AccessibleName = name, Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Palette.White,
            ForeColor = Palette.Ink, BorderStyle = BorderStyle.None
        };
    }
}
