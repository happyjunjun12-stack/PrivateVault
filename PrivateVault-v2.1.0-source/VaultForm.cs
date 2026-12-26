using System.Diagnostics;
using System.Runtime.InteropServices;

namespace PrivateVault;

internal sealed class VaultForm : Form
{
    private const string VersionText = "V2.1";
    private enum ActionKind { Wait, Unlock, Lock, Check }
    private readonly VaultController controller;
    private readonly RecoveryStore store;
    private readonly string? executable;
    private readonly bool test;
    private readonly NotifyIcon tray = new();
    private readonly ContextMenuStrip trayMenu = new();
    private readonly ToolStripMenuItem trayUnlock, trayLock, trayCheck;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 2000 };
    private readonly System.Windows.Forms.Timer animation = new() { Interval = 50 };
    private readonly Dictionary<VaultStatus, Icon> icons = [];
    private readonly SymbolBadge badge = new();
    private readonly Icon? appBrand = AppBrand.Load();
    private readonly Bitmap? brandImage;
    private readonly VaultCard hero = new();
    private readonly Label status, hint, drive, idleText, safety, connection, checkedAt;
    private readonly VaultButton main, secondary, password, recheck, settings;
    private readonly TableLayoutPanel content;
    private readonly Panel header;
    private readonly FlowLayoutPanel actions;
    private VaultStatus? lastStatus;
    private ActionKind nextAction;
    private int idleMinutes = 5;
    private DateTime lastConnectionProbe = DateTime.MinValue;
    private bool? driverResponding;
    private bool programAvailable;
    private Color fadeFrom, fadeTo;
    private int fadeStep;

    internal VaultForm(VaultController controller, RecoveryStore store, string? executable, bool test = false)
    {
        this.controller = controller;
        this.store = store;
        this.executable = executable;
        this.test = test;
        programAvailable = executable is not null && (test || File.Exists(executable));
        Text = "私人保险箱 " + VersionText;
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Segoe UI", 10);
        FormBorderStyle = FormBorderStyle.None;
        MinimumSize = new Size(654, 470);
        ClientSize = new Size(756, 632);
        Padding = new Padding(6);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = VaultTheme.Background;
        ForeColor = VaultTheme.Ink;
        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.Alt && e.KeyCode == Keys.F4) { e.Handled = e.SuppressKeyPress = true; Close(); }
        };

        if (appBrand != null) Icon = appBrand;
        header = new Panel { Dock = DockStyle.Top, Height = 86, TabIndex = 1, Width = 744 };
        if (appBrand is not null)
        {
            brandImage = appBrand.ToBitmap();
            header.Controls.Add(new PictureBox { Image = brandImage, SizeMode = PictureBoxSizeMode.Zoom,
                Bounds = new Rectangle(23, 15, 51, 51), TabStop = false, AccessibleName = "私人保险箱图标" });
        }
        else
        {
            header.Controls.Add(new SymbolBadge { Glyph = "\uE72E", Bounds = new Rectangle(23, 15, 51, 51),
                Tint = VaultTheme.Navy, Accent = Color.White });
        }
        LabelAt(header, "私人保险箱", 86, 7, 300, 41, 15, VaultTheme.Navy, true);
        LabelAt(header, "PRIVATE VAULT", 88, 46, 290, 23, 7.5f, VaultTheme.Muted, true);
        var windowTools = new FlowLayoutPanel { Anchor = AnchorStyles.Top | AnchorStyles.Right,
            WrapContents = false, Size = new Size(175, 42), Location = new Point(551, 19) };
        var version = LabelAt(windowTools, VersionText, 0, 0, 60, 34, 9, VaultTheme.Muted, true);
        version.TextAlign = ContentAlignment.MiddleCenter;
        AddCaption("最小化", "\uE921", () => WindowState = FormWindowState.Minimized);
        AddCaption("关闭", "\uE8BB", Close);
        header.Controls.Add(windowTools);
        header.MouseDown += DragHeader;
        foreach (Control element in header.Controls)
            if (element != windowTools) element.MouseDown += DragHeader;

        var viewport = new Panel { Dock = DockStyle.Fill, AutoScroll = true, TabIndex = 0 };
        content = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 1, RowCount = 4,
            Padding = new Padding(22, 0, 22, 0), AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (int height in new[] { 212, 133, 98, 80 })
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, height));
        viewport.Controls.Add(content);
        Controls.Add(viewport);
        Controls.Add(header);

        AddSection(hero, 0);

        badge.Bounds = new Rectangle(24, 24, 72, 72);
        hero.Controls.Add(badge);
        status = LabelAt(hero, "", 112, 14, 520, 54, 18, VaultTheme.Navy, true);
        status.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
        status.AccessibleName = "保险箱状态";
        hint = LabelAt(hero, "", 114, 68, 548, 38, 9, VaultTheme.Muted);
        hint.Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top;
        actions = new FlowLayoutPanel { Bounds = new Rectangle(24, 124, 644, 52),
            Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top, WrapContents = false, BackColor = Color.White };
        hero.Controls.Add(actions);
        main = AddButton(actions, "", "", 230, 49, true);
        secondary = AddButton(actions, "", "", 221, 49);
        actions.SizeChanged += (_, _) =>
        {
            main.Width = secondary.Width = Math.Max(1, actions.ClientSize.Width / 2 - main.Margin.Right);
        };
        main.Width = secondary.Width = actions.ClientSize.Width / 2 - main.Margin.Right;
        main.Click += async (_, _) => await RunPrimary();
        secondary.Click += async (_, _) =>
        {
            var view = controller.View;
            if (view.Status == VaultStatus.Failed && view.CanLock) await RequestLock();
            else if (view.Status == VaultStatus.Failed && view.CanUnlock) await StartUnlock();
            else if (view.CanOpen) OpenVault();
            else LaunchVeraCrypt();
        };

        var info = new VaultCard();
        AddSection(info, 1);
        LabelAt(info, "保险箱信息", 23, 13, 210, 28, 10, VaultTheme.Navy, true);
        var infoGrid = Grid(info, new Rectangle(22, 49, 648, 62), 4);
        infoGrid.ColumnStyles[0].Width = 19;
        infoGrid.ColumnStyles[1].Width = 32;
        infoGrid.ColumnStyles[2].Width = 25;
        infoGrid.ColumnStyles[3].Width = 24;
        drive = AddMetric(infoGrid, 0, "目标盘符", "");
        var name = AddMetric(infoGrid, 1, "容器名称", Path.GetFileName(store.Container));
        name.AutoEllipsis = true;
        idleText = AddMetric(infoGrid, 2, "闲置自动锁定", "");
        safety = AddMetric(infoGrid, 3, "安全状态", "");

        var quick = new Panel { BackColor = VaultTheme.Background };
        AddSection(quick, 2);
        LabelAt(quick, "快捷操作", 0, 0, 196, 30, 10, VaultTheme.Navy, true);
        var quickGrid = Grid(quick, new Rectangle(0, 38, 694, 48), 3);
        password = AddQuick(quickGrid, 0, "修改保险箱密码", "\uE8D7", PasswordGuide);
        recheck = AddQuick(quickGrid, 1, "重新检查状态", "\uE72C", () => controller.Refresh(requested: true));
        settings = AddQuick(quickGrid, 2, "安全设置", "\uE713", EditSettings);

        var footer = new Panel { BackColor = VaultTheme.Background };
        AddSection(footer, 3);
        footer.Controls.Add(new Panel { BackColor = VaultTheme.Border, Dock = DockStyle.Top, Height = 1 });
        var footerGrid = Grid(footer, new Rectangle(0, 13, 692, 29), 3);
        footerGrid.ColumnStyles[0].Width = 44;
        footerGrid.ColumnStyles[1].Width = 37;
        footerGrid.ColumnStyles[2].Width = 19;
        connection = FooterLabel(footerGrid, 0, "", ContentAlignment.MiddleLeft);
        checkedAt = FooterLabel(footerGrid, 1, "", ContentAlignment.MiddleCenter);
        FooterLabel(footerGrid, 2, "本地保护", ContentAlignment.MiddleRight);
        LabelAt(footer, "离开电脑前，请确认 O: 已卸载。", 0, 44, 530, 26, 8.5f, VaultTheme.Muted);

        LoadIdleSetting();
        trayMenu.Renderer = new ToolStripProfessionalRenderer(new TrayPalette()) { RoundedEdges = true };
        trayMenu.Font = new Font("Segoe UI", 10);
        trayMenu.ForeColor = VaultTheme.Navy;
        trayMenu.Items.Add("打开私人保险箱", null, (_, _) => ShowWindow());
        trayUnlock = new ToolStripMenuItem("解锁保险箱", null, async (_, _) => await StartUnlock());
        trayLock = new ToolStripMenuItem("立即锁定", null, async (_, _) => await RequestLock());
        trayCheck = new ToolStripMenuItem("重新检查状态", null, (_, _) => controller.Refresh(requested: true));
        trayMenu.Items.AddRange([trayUnlock, trayLock, trayCheck, new ToolStripSeparator()]);
        trayMenu.Items.Add("退出程序", null, (_, _) => { ShowWindow(); Close(); });
        tray.ContextMenuStrip = trayMenu;
        tray.DoubleClick += (_, _) => ShowWindow();
        Resize += (_, _) => { if (WindowState == FormWindowState.Minimized) Hide(); };
        Activated += (_, _) => controller.Refresh();
        if (!test) FormClosing += CheckClosing;
        timer.Tick += async (_, _) => await controller.Tick(Native.IdleMilliseconds(), idleMinutes);
        animation.Tick += (_, _) => Animate();
        hero.SizeChanged += (_, _) =>
        {
            hint.Width = Math.Max(1, hero.Width - hint.Left - badge.Left);
            actions.Width = Math.Max(1, hero.Width - actions.Left * 2 + main.Margin.Right);
            FitStatusMessage();
        };
        controller.Changed += Render;
        Render();
        if (!test) { tray.Visible = true; timer.Start(); }

        void AddCaption(string name, string glyph, Action run)
        {
            var button = new VaultButton { Caption = true, Glyph = glyph, AccessibleName = name, Text = name,
                Size = new Size(43, 34), Margin = new Padding(0, 3, 3, 0), BackColor = VaultTheme.Background };
            button.Click += (_, _) => run();
            windowTools.Controls.Add(button);
        }
    }

    private void AddSection(Panel panel, int row)
    {
        panel.Dock = DockStyle.Fill;
        panel.Margin = new Padding(0, 0, 0, row < 2 ? 12 : 0);
        content.Controls.Add(panel, 0, row);
        panel.Width = 696;
    }

    private static Label LabelAt(Control parent, string text, int x, int y, int width, int height,
        float size, Color color, bool bold = false)
    {
        var label = new Label { Text = text, Bounds = new Rectangle(x, y, width, height),
            ForeColor = color, BackColor = Color.Transparent, UseMnemonic = false,
            Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
            TextAlign = ContentAlignment.MiddleLeft };
        parent.Controls.Add(label);
        return label;
    }

    private static TableLayoutPanel Grid(Control parent, Rectangle bounds, int columns)
    {
        var grid = new TableLayoutPanel { Bounds = bounds, BackColor = Color.Transparent,
            ColumnCount = columns, RowCount = 1, Anchor = AnchorStyles.Left | AnchorStyles.Right | AnchorStyles.Top };
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (int i = 0; i < columns; i++) grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / columns));
        parent.Controls.Add(grid);
        return grid;
    }

    private static Label AddMetric(TableLayoutPanel parent, int column, string key, string value)
    {
        var panel = new Panel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 7, 0), BackColor = Color.Transparent };
        parent.Controls.Add(panel, column, 0);
        var metricTitle = LabelAt(panel, key, 2, 0, 106, 24, 8.25f, VaultTheme.Muted);
        var label = LabelAt(panel, value, 2, 26, 106, 31, 9.5f, VaultTheme.Navy, true);
        panel.SizeChanged += (_, _) => SizeMetrics();
        SizeMetrics();
        void SizeMetrics()
        {
            metricTitle.Width = label.Width = Math.Max(0, panel.ClientSize.Width - 4);
        }
        return label;
    }

    private static VaultButton AddButton(Control parent, string text, string glyph, int width, int height,
        bool primary = false, Color? surface = null)
    {
        var button = new VaultButton { Text = text, Glyph = glyph, Primary = primary,
            BackColor = surface ?? Color.White, Size = new Size(width, height),
            Margin = new Padding(0, 0, 10, 0), Font = new Font("Segoe UI", 9.5f, FontStyle.Bold) };
        parent.Controls.Add(button);
        return button;
    }

    private static VaultButton AddQuick(TableLayoutPanel grid, int column, string text, string glyph, Action run)
    {
        var button = new VaultButton { Text = text, Glyph = glyph, Dock = DockStyle.Fill, BackColor = VaultTheme.Background,
            Font = new Font("Segoe UI", 8.5f, FontStyle.Regular), Margin = new Padding(0, 0, column == 2 ? 0 : 10, 2) };
        button.Click += (_, _) => run();
        grid.Controls.Add(button, column, 0);
        return button;
    }

    private static Label FooterLabel(TableLayoutPanel grid, int column, string text, ContentAlignment alignment)
    {
        var label = new Label { Text = text, Dock = DockStyle.Fill, Margin = Padding.Empty,
            BackColor = Color.Transparent, ForeColor = VaultTheme.Muted, TextAlign = alignment, Font = new Font("Segoe UI", 8.5f) };
        grid.Controls.Add(label, column, 0);
        return label;
    }

    private void Render()
    {
        var view = controller.View;
        var (title, accent, tint, glyph) = view.Status switch
        {
            VaultStatus.Locked => ("已上锁", VaultTheme.Navy, ColorTranslator.FromHtml("#E8F1FB"), "\uE72E"),
            VaultStatus.Unlocked => ("已解锁", ColorTranslator.FromHtml("#147650"), ColorTranslator.FromHtml("#E3F6EC"), "\uE785"),
            VaultStatus.Unlocking => ("正在解锁", VaultTheme.Blue, ColorTranslator.FromHtml("#E8F1FB"), "\uE785"),
            VaultStatus.Locking => ("正在锁定", VaultTheme.Blue, ColorTranslator.FromHtml("#E8F1FB"), "\uE72E"),
            VaultStatus.Unknown => ("状态未知", ColorTranslator.FromHtml("#855A14"), ColorTranslator.FromHtml("#FFF1D4"), "\uE7BA"),
            _ => ("操作失败", ColorTranslator.FromHtml("#A63340"), ColorTranslator.FromHtml("#FCE9EC"), "\uE783")
        };
        if (view.Status == VaultStatus.Failed && (view.CanOpen || view.RecoveryLock))
            title = "已解锁 · 锁定失败";
        if (view.Status != lastStatus || status.Text != title)
        {
            fadeFrom = lastStatus.HasValue ? badge.Tint : tint;
            fadeTo = tint;
            fadeStep = 0;
            badge.Accent = accent;
            badge.Glyph = glyph;
            badge.Busy = view.Busy;
            if (!icons.TryGetValue(view.Status, out var icon))
                icons[view.Status] = icon = VaultTheme.TrayIcon(glyph, view.Status == VaultStatus.Unlocked ?
                    ColorTranslator.FromHtml("#16A36A") : accent);
            tray.Icon = icon;
            if (Icon != (appBrand ?? icon)) Icon = appBrand ?? icon;
            tray.Text = $"私人保险箱 {VersionText} · {title}";
            if (view.Status == VaultStatus.Failed && !Visible && tray.Visible)
                tray.ShowBalloonTip(4500, "私人保险箱", view.Message, ToolTipIcon.Warning);
            lastStatus = view.Status;
            if (!test && SystemInformation.IsMenuAnimationEnabled) animation.Start();
            else badge.Tint = tint;
            badge.Invalidate();
        }

        status.Text = title;
        status.ForeColor = accent;
        hint.Text = view.Occupied is null && !view.Busy && view.Status == VaultStatus.Unknown
            ? "无法确认 O: 空闲或目标卷已在其他位置挂载。请在 VeraCrypt 手动核实。"
            : view.Message;
        FitStatusMessage();
        hint.ForeColor = view.Status is VaultStatus.Unknown or VaultStatus.Failed ? accent : VaultTheme.Muted;
        trayUnlock.Enabled = view.CanUnlock;
        trayLock.Enabled = view.CanLock;
        trayLock.Text = view.RecoveryLock ? "确认后锁定" : "立即锁定";
        trayCheck.Enabled = !view.Busy;
        nextAction = view.Busy ? ActionKind.Wait : view.Status == VaultStatus.Failed ? ActionKind.Check :
            view.CanLock ? ActionKind.Lock : view.CanUnlock ? ActionKind.Unlock : ActionKind.Check;
        (main.Text, main.Glyph) = nextAction switch
        {
            ActionKind.Wait => (view.Status == VaultStatus.Unlocking ? "正在解锁…" : "正在锁定…", "\uE72C"),
            ActionKind.Lock => (view.RecoveryLock ? "确认后锁定" : "立即锁定", "\uE72E"),
            ActionKind.Unlock => ("解锁保险箱", "\uE785"),
            _ => ("重新检查状态", "\uE72C")
        };
        main.Enabled = !view.Busy;
        if (view.Status == VaultStatus.Failed && (view.CanLock || view.CanUnlock))
        {
            secondary.Text = view.CanLock ? (view.RecoveryLock ? "确认后锁定" : "重试锁定") : "重试解锁";
            secondary.Glyph = "\uE72C";
        }
        else
        {
            secondary.Text = view.CanOpen ? "打开保险箱" : "打开 VeraCrypt";
            secondary.Glyph = view.CanOpen ? "\uE838" : "\uE8A7";
        }
        drive.Text = view.CanOpen || view.RecoveryLock ? "O:" : view.Occupied == true ? "O: 待核实" :
            view.Occupied == false ? "O:" : "待检查";
        idleText.Text = $"{idleMinutes} 分钟";
        safety.Text = view.RecoveryLock ? "待确认锁定" : view.CanOpen ? "已解锁" : view.Status == VaultStatus.Locked ? "未挂载" : title;
        if (!view.Busy)
        {
            var now = DateTime.Now;
            checkedAt.Text = $"状态检查  {now:HH:mm:ss}";
            if (!test && now - lastConnectionProbe > TimeSpan.FromSeconds(6))
            {
                programAvailable = executable is not null && File.Exists(executable);
                driverResponding = programAvailable ? Native.AnyMounted() : null;
                lastConnectionProbe = now;
            }
        }
        secondary.Visible = !view.Busy && (view.CanOpen || programAvailable ||
            (view.Status == VaultStatus.Failed && (view.CanLock || view.CanUnlock)));
        secondary.Enabled = !view.Busy;
        password.Enabled = !view.Busy && programAvailable;
        recheck.Enabled = settings.Enabled = !view.Busy;
        connection.Text = !programAvailable ? "VeraCrypt · 未找到" :
            driverResponding is not null || test ? "VeraCrypt · 驱动可用" : "VeraCrypt · 程序可用";
        main.Invalidate();
        secondary.Invalidate();
    }

    private async Task RunPrimary()
    {
        switch (nextAction)
        {
            case ActionKind.Unlock: await StartUnlock(); break;
            case ActionKind.Lock: await RequestLock(); break;
            case ActionKind.Check: controller.Refresh(requested: true); break;
        }
    }

    private async Task StartUnlock()
    {
        if (await controller.Unlock() && controller.View.CanOpen) OpenVault();
    }

    private void Animate()
    {
        float weight = Math.Min(1, ++fadeStep / 4f);
        badge.Tint = Color.FromArgb((int)(fadeFrom.R + (fadeTo.R - fadeFrom.R) * weight),
            (int)(fadeFrom.G + (fadeTo.G - fadeFrom.G) * weight), (int)(fadeFrom.B + (fadeTo.B - fadeFrom.B) * weight));
        if (badge.Busy && Visible) badge.Advance(); else badge.Invalidate();
        if ((!badge.Busy && weight == 1) || !Visible) animation.Stop();
    }

    private void LoadIdleSetting()
    {
        try
        {
            if (int.TryParse(File.ReadAllText(store.SettingsPath), out int value) && value is >= 1 and <= 240)
                idleMinutes = value;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private void EditSettings()
    {
        if (controller.View.Busy) return;
        using var dialog = new Form { Text = "安全设置", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(430, 230), FormBorderStyle = FormBorderStyle.FixedDialog, ShowInTaskbar = false,
            MinimizeBox = false, MaximizeBox = false, Font = Font, BackColor = VaultTheme.Background,
            AutoScaleMode = AutoScaleMode.Dpi, AutoScaleDimensions = new SizeF(96, 96) };
        LabelAt(dialog, "闲置自动锁定", 24, 17, 370, 40, 18, VaultTheme.Navy, true);
        LabelAt(dialog, "连续未使用键盘或鼠标达到设定时间后，尝试正常锁定。", 24, 63, 378, 43, 10, VaultTheme.Muted);
        var minutes = new NumericUpDown { Minimum = 1, Maximum = 240, Value = idleMinutes,
            AccessibleName = "闲置自动锁定分钟数", Location = new Point(24, 119), Width = 95 };
        dialog.Controls.Add(minutes);
        LabelAt(dialog, "分钟", 129, 116, 74, 27, 10, VaultTheme.Ink);
        var buttons = new FlowLayoutPanel { Bounds = new Rectangle(198, 173, 210, 43) };
        dialog.Controls.Add(buttons);
        var save = AddButton(buttons, "保存", "", 95, 39, true, VaultTheme.Background);
        var cancel = AddButton(buttons, "取消", "", 95, 39, surface: VaultTheme.Background);
        save.DialogResult = DialogResult.OK;
        cancel.DialogResult = DialogResult.Cancel;
        dialog.AcceptButton = save;
        dialog.CancelButton = cancel;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        idleMinutes = (int)minutes.Value;
        Render();
        if (test) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(store.SettingsPath)!);
            File.WriteAllText(store.SettingsPath, idleMinutes.ToString());
            controller.ExternalNotice($"自动锁定时间已设为 {idleMinutes} 分钟。");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            store.Log("settings-save-failed", ex.HResult);
            controller.ExternalNotice("无法保存自动锁定时间，本次运行仍有效。");
        }
    }

    protected override void WndProc(ref Message m)
    {

        base.WndProc(ref m);
        if (m.Msg != 0x0084 || m.Result.ToInt64() != 1 || WindowState != FormWindowState.Normal) return;
        long xy = m.LParam.ToInt64();
        Point point = PointToClient(new Point(unchecked((short)xy), unchecked((short)(xy >> 16))));
        int margin = Math.Max(5, DeviceDpi / 16);
        bool left = point.X < margin, right = point.X >= ClientSize.Width - margin;
        bool top = point.Y < margin, bottom = point.Y >= ClientSize.Height - margin;
        int hit = top ? left ? 13 : right ? 14 : 12 : bottom ? left ? 16 : right ? 17 : 15 :
            left ? 10 : right ? 11 : header is not null && point.Y < header.Height &&
                point.X < ClientSize.Width - header.Height * 1.75 ? 2 : 1;
        m.Result = (IntPtr)hit;
    }

    private void FitStatusMessage()
    {
        if (hint.Width <= 0) return;
        float scale = hint.Font.Height / 24f;
        int height = TextRenderer.MeasureText(hint.Text, hint.Font, new Size(hint.Width - 2, 10000),
            TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl).Height;
        int requested = Math.Max((int)(36 * scale), height + 6);
        int buttonTop = Math.Max(badge.Bottom, hint.Top + requested) + (int)(16 * scale);
        float sectionHeight = buttonTop + actions.Height + 30 * scale;
        if (Math.Abs(content.RowStyles[0].Height - sectionHeight) < 1 && hint.Height == requested) return;
        hint.Height = requested;
        actions.Top = buttonTop;
        content.RowStyles[0].Height = sectionHeight;
    }

    [DllImport("user32.dll")] private static extern bool ReleaseCapture();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);

    private void DragHeader(object? sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        ReleaseCapture();
        SendMessage(Handle, 0x00A1, (IntPtr)2, IntPtr.Zero);
    }

    internal bool HasKeyboardFocusPath()
    {
        main.Select();
        return main.Focused && SelectNextControl(main, true, true, true, true) && secondary.Focused;
    }

    internal string MainActionText => main.Text;
    internal bool MainActionEnabled => main.Enabled;
    internal bool TrayUnlockEnabled => trayUnlock.Enabled;
    internal bool TrayLockEnabled => trayLock.Enabled;
    internal string TrayStateText => tray.Text;
    internal string StatusText => status.Text;
    internal bool FullLayout => content.Parent is Panel panel && !panel.VerticalScroll.Visible && !panel.HorizontalScroll.Visible && header.Bounds.Bottom <= panel.Top && hint.Bottom < actions.Top && actions.Bottom < hero.Height;
    internal bool HasUsableLayout => main.Width >= 140 && hint.Width >= 350 &&
        main.Right <= main.Parent!.ClientSize.Width && status.Right <= hero.ClientSize.Width;

    private sealed class TrayPalette : ProfessionalColorTable
    {
        public override Color MenuItemSelected => ColorTranslator.FromHtml("#E8F1FB");
        public override Color MenuItemBorder => VaultTheme.Border;
        public override Color ToolStripDropDownBackground => Color.White;
        public override Color ImageMarginGradientBegin => VaultTheme.Background;
        public override Color ImageMarginGradientMiddle => VaultTheme.Background;
        public override Color ImageMarginGradientEnd => VaultTheme.Background;
    }
    private async Task RequestLock()
    {
        controller.Refresh();
        var candidate = controller.RecoveryCandidate;
        if (candidate is not null)
        {
            ShowWindow();
            if (MessageBox.Show(this, $"已核对 O: 与恢复记录及容器路径一致。\n\n{store.Container}\n\n请在 VeraCrypt 确认后，选择“是”尝试正常卸载。",
                "确认恢复锁定", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
        }
        await controller.Lock(candidate);
    }

    private void PasswordGuide()
    {
        var occupied = controller.View.Occupied;
        var instructions = "请先在 VeraCrypt 中确认目标容器已从所有盘符卸载。\n\n" +
            $"1. 在 VeraCrypt 主窗口选择「选择文件 / Select File」，指定：\n{store.Container}\n\n" +
            "2. 选择「卷 / Volumes → 更改卷密码 / Change Volume Password」。\n\n" +
            "3. 只在 VeraCrypt 输入旧密码和新密码。以 VeraCrypt 的提示为准。完成后返回这里并点击「重新检查状态」。";
        if (occupied != false)
            instructions = "当前 O: 有占用或状态未知。请先核对并正常卸载目标容器。\n\n" + instructions;
        if (MessageBox.Show(this, instructions + "\n\n现在打开 VeraCrypt？", "修改保险箱密码",
            MessageBoxButtons.YesNo, MessageBoxIcon.Information) == DialogResult.Yes && LaunchVeraCrypt())
            controller.ExternalNotice("已打开 VeraCrypt。密码修改结果由 VeraCrypt 显示，返回后会重新检查挂载状态。");
    }

    private bool LaunchVeraCrypt()
    {
        if (controller.View.Busy || executable is null) return false;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(executable) { UseShellExecute = false });
            if (process is null) throw new InvalidOperationException();
            store.Log("veracrypt-gui-opened");
            return true;
        }
        catch (Exception ex)
        {
            store.Log("veracrypt-gui-error", ex.HResult);
            controller.ExternalNotice("无法启动 VeraCrypt 主窗口。请检查程序位置。");
            return false;
        }
    }

    private void OpenVault()
    {
        controller.Refresh();
        if (!controller.View.CanOpen) return;
        try
        {
            var launch = new ProcessStartInfo(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
            launch.ArgumentList.Add(@"O:\");
            using var process = Process.Start(launch);
        }
        catch (Exception ex)
        {
            store.Log("explorer-open-error", ex.HResult);
            controller.ExternalNotice("保险箱已解锁，但无法打开资源管理器。");
        }
    }

    private void CheckClosing(object? sender, FormClosingEventArgs e)
    {
        // Leave the journal intact when Windows ends this session.
        if (e.CloseReason is CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing) return;
        if (controller.TryClose()) return;
        e.Cancel = true;
        ShowWindow();
        MessageBox.Show(this, controller.View.Busy ? "请等待正在执行的操作完成。" :
            "请先安全锁定保险箱。若 O: 归属不明，请在 VeraCrypt 核实后处理。", "私人保险箱");
    }

    private void ShowWindow()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
        if (!test && badge.Busy && SystemInformation.IsMenuAnimationEnabled) animation.Start();
    }



    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            controller.Changed -= Render;
            timer.Dispose();
            animation.Dispose();
            tray.Dispose();
            trayMenu.Dispose();
            foreach (var icon in icons.Values) icon.Dispose();
            brandImage?.Dispose();
            appBrand?.Dispose();
        }
        base.Dispose(disposing);
    }
}







