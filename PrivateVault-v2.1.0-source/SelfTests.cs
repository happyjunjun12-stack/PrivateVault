namespace PrivateVault;

internal static class SelfTests
{
    private const string SampleContainer = @"C:\Vaults\example.hc";
    private static readonly Guid RuntimeToken = Guid.NewGuid();
    private static readonly MountIdentity Identity = new(42, @"\\?\Volume{731ce113-3e7b-4d20-aadf-65dfc1053c87}\");
    private static readonly DriveState Free = new(false);
    private static readonly DriveState Mounted = new(true, Identity);
    private static readonly DriveState Occupied = new(true);

    private sealed class Fake : IVaultBackend
    {
        internal DriveState Drive = Free;
        internal readonly List<VaultCommand> Calls = [];
        internal Func<VaultCommand, Task<int>>? Handle;
        internal Func<DriveState>? Inspect;
        public bool CanRun => true;
        public bool CanMount => CanRun;
        public bool NativeOperationMayBeRunning { get; set; }
        public DriveState Probe() => Inspect?.Invoke() ?? Drive;
        public async Task<int> Run(VaultCommand command)
        {
            Calls.Add(command);
            if (Handle is not null) return await Handle(command);
            if (command == VaultCommand.Unlock) Drive = Mounted;
            if (command == VaultCommand.Lock) Drive = Free;
            return 0;
        }
    }

    internal static int Run(string report)
    {
        var lines = new List<string>();
        void Check(string test, bool pass) => lines.Add($"{(pass ? "PASS" : "FAIL")}  {test}");
        var root = Path.Combine(Path.GetTempPath(), "PrivateVaultV2-tests-" + Guid.NewGuid().ToString("N"));
        int i = 0;
        RecoveryStore NewStore() => new(Path.Combine(root, (++i).ToString()), SampleContainer);
        try
        {
            var list = new byte[17424];
            Check("驱动列表为空", Native.ListIsClear(list, SampleContainer));
            BitConverter.TryWriteBytes(list.AsSpan(), 1u << 14);
            Check("驱动 O: 已占用，拒绝挂载", !Native.ListIsClear(list, SampleContainer));
            BitConverter.TryWriteBytes(list.AsSpan(), 1u << 15);
            System.Text.Encoding.Unicode.GetBytes(@"\??\" + SampleContainer).CopyTo(list, 4 + 15 * 520);
            Check("P: 已挂载同一容器，拒绝接管", !Native.ListIsClear(list, SampleContainer));
            TestController().GetAwaiter().GetResult();
            var sample = VaultProfile.ValidatePaths(@"C:\Tools\VeraCrypt.exe", SampleContainer);
            var configFile = Path.Combine(root, "profile.json");
            sample!.Save(configFile);
            Check("示例配置原子写入并能读取", VaultProfile.Read(configFile) == sample);
            Check("拒绝非 VeraCrypt 程序、相对路径、设备共享路径与目标盘容器",
                VaultProfile.ValidatePaths(@"C:\Tools\other.exe", SampleContainer) is null &&
                VaultProfile.ValidatePaths(@"C:VeraCrypt.exe", SampleContainer) is null &&
                VaultProfile.ValidatePaths(@"C:\Tools\VeraCrypt.exe", @"\\test\share\vault.hc") is null &&
                VaultProfile.ValidatePaths(@"C:\Tools\VeraCrypt.exe", @"O:\vault.hc") is null);
            Check("容器路径作为单个参数且不变更挂载盘符",
                Commands.Mount(@"C:\Example Vault\example.hc")[2] == @"C:\Example Vault\example.hc" &&
                Commands.Mount(SampleContainer)[4] == "O");

            ApplicationConfiguration.Initialize();
            var uiStore = NewStore();
            var uiFake = new Fake();
            var ui = new VaultController(uiFake, uiStore, RuntimeToken);
            using var form = new VaultForm(ui, uiStore, "VeraCrypt.exe", test: true);
            form.StartPosition = FormStartPosition.Manual;
            form.Location = new Point(-20000, -20000);
            form.ShowInTaskbar = false;
            form.Show();
            Application.DoEvents();
            Check("WinForms 窗口、托盘与状态控件初始化", form.Controls.Cast<Control>().All(c => c.IsHandleCreated));
            var screenshots = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(report))!, "screenshots");
            Directory.CreateDirectory(screenshots);
            Capture("01-locked");
            Check("默认窗口完整显示，无水平或垂直滚动条", form.FullLayout);
            lines.Add($"INFO  本机 WinForms 渲染 DPI：{form.DeviceDpi}");
            Check("键盘从主按钮按 Tab 进入次要操作", form.HasKeyboardFocusPath());
            Check("已上锁界面以解锁为主操作，托盘同步", form.MainActionText == "解锁保险箱" &&
                form.TrayUnlockEnabled && !form.TrayLockEnabled && form.TrayStateText.EndsWith(form.StatusText));

            var unlockGate = new TaskCompletionSource<int>();
            uiFake.Handle = command => command == VaultCommand.Unlock ? unlockGate.Task : Task.FromResult(0);
            var unlocking = ui.Unlock();
            Capture("02-unlocking");
            Check("正在解锁：主按钮与托盘禁止重复操作", form.StatusText == "正在解锁" &&
                !form.MainActionEnabled && !form.TrayUnlockEnabled && !form.TrayLockEnabled);
            uiFake.Drive = Mounted;
            unlockGate.SetResult(0);
            Pump(unlocking);
            Capture("03-unlocked");
            Check("已解锁界面以锁定为主操作，托盘同步", form.MainActionText == "立即锁定" &&
                !form.TrayUnlockEnabled && form.TrayLockEnabled && form.TrayStateText.EndsWith(form.StatusText));

            var lockGate = new TaskCompletionSource<int>();
            uiFake.Handle = command => command == VaultCommand.Lock ? lockGate.Task : Task.FromResult(0);
            var locking = ui.Lock();
            Capture("04-locking");
            Check("正在锁定：动作禁用，托盘提示同步", form.StatusText == "正在锁定" &&
                !form.MainActionEnabled && !form.TrayLockEnabled && form.TrayStateText.EndsWith(form.StatusText));
            lockGate.SetResult(1);
            Pump(locking);
            Capture("05-error");
            Check("操作失败显示复查入口，保留已核验挂载的锁定能力", form.StatusText.Contains("已解锁") && form.StatusText.Contains("锁定失败") &&
                form.MainActionText == "重新检查状态" && form.TrayLockEnabled);

            uiFake.Drive = Occupied;
            ui.Refresh(requested: true);
            Capture("06-unknown");
            Check("占用状态禁止解锁和锁定", form.MainActionText == "重新检查状态" &&
                !form.TrayUnlockEnabled && !form.TrayLockEnabled && form.StatusText == "状态未知");

            form.ClientSize = new Size(620, 480);
            Application.DoEvents();
            Capture("07-compact");
            Check("窄窗口布局及主操作可用", form.HasUsableLayout && form.MainActionEnabled);
            form.ClientSize = new Size(920, 760);
            Application.DoEvents();
            Check("宽窗口布局及状态区域尺寸有效", form.HasUsableLayout);
            form.ClientSize = new Size(756, 721);
            form.Scale(new SizeF(1.5f, 1.5f));
            Application.DoEvents();
            Check("150% 控件布局模拟：主操作和状态区域尺寸有效", form.HasUsableLayout);
            Check("测试期间未启动实际 VeraCrypt", uiFake.Calls.SequenceEqual(
                [VaultCommand.Wipe, VaultCommand.Unlock, VaultCommand.Lock]));

            void Capture(string name)
            {
                Application.DoEvents();
                using var image = new Bitmap(form.Width, form.Height);
                form.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                image.Save(Path.Combine(screenshots, name + ".png"));
            }

            static void Pump(Task operation)
            {
                var limit = DateTime.UtcNow.AddSeconds(5);
                while (!operation.IsCompleted && DateTime.UtcNow < limit)
                {
                    Application.DoEvents();
                    Thread.Sleep(10);
                }
                if (!operation.IsCompleted) throw new TimeoutException();
                operation.GetAwaiter().GetResult();
            }
        }
        catch (Exception ex)
        {
            lines.Add($"FAIL  自检异常：{ex}");
        }
        finally
        {
            File.WriteAllLines(report, lines);
        }
        return lines.Any(line => line.StartsWith("FAIL", StringComparison.Ordinal)) ? 1 : 0;

        async Task TestController()
        {
            var backend = new Fake();
            var store = NewStore();
            var vault = new VaultController(backend, store, RuntimeToken);
            Check("空闲 O: 识别为已上锁", vault.View.Status == VaultStatus.Locked && vault.View.CanUnlock);

            backend.Drive = Occupied;
            vault.Refresh();
            Check("非目标盘占用为状态未知，禁止卸载",
                vault.View.Status == VaultStatus.Unknown && !vault.View.CanLock && !await vault.Lock() && backend.Calls.Count == 0);
            backend.Drive = new(null);
            vault.Refresh(requested: true);
            Check("盘符查询失败不会被当作空闲", vault.View.Status == VaultStatus.Unknown && !vault.View.CanUnlock);
            backend.Drive = Free;
            vault.Refresh(requested: true);

            var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
            backend.Handle = command => command == VaultCommand.Unlock ? gate.Task : Task.FromResult(0);
            var inProgress = vault.Unlock();
            Check("解锁意图原子写入，界面进入正在解锁",
                store.Read().Record?.Operation == Operation.Unlocking && vault.View.Status == VaultStatus.Unlocking);
            Check("重复请求被拦截且只发出一次挂载命令",
                !await vault.Unlock() && !await vault.Lock() && backend.Calls.Count(c => c == VaultCommand.Unlock) == 1);
            var pendingBackend = new Fake { NativeOperationMayBeRunning = true };
            var pending = new VaultController(pendingBackend, store, RuntimeToken);
            bool refusedPending = !pending.View.CanUnlock && !await pending.Unlock();
            pendingBackend.NativeOperationMayBeRunning = false;
            pending.Refresh(requested: true);
            Check("异常退出后原密码窗口可能未关闭：阻止二次解锁，关闭后可复查",
                refusedPending && pending.View.CanUnlock && pendingBackend.Calls.Count == 0);
            backend.Drive = Mounted;
            gate.SetResult(0);
            Check("路径身份确认后才显示已解锁并持久化",
                await inProgress && vault.View.CanOpen && store.Read().Record is { Operation: Operation.Mounted, Mount: not null });

            var recovered = new VaultController(backend, store, RuntimeToken);
            backend.Handle = null;
            int before = backend.Calls.Count;
            await recovered.Tick(600000, 5);
            bool rejected = !await recovered.Lock();
            Check("模拟进程异常退出再启动：遗留同一挂载需用户确认，自动计时及无确认请求均不卸载",
                recovered.View.RecoveryLock && rejected && before == backend.Calls.Count && !recovered.TryClose());

            backend.Handle = command => Task.FromResult(command == VaultCommand.Lock ? 1 : 0);
            Check("模拟卷被占用：非强制卸载失败保留身份和挂载记录",
                !await recovered.Lock(Identity) && recovered.View.Status == VaultStatus.Failed &&
                recovered.View.RecoveryLock && recovered.View.CanLock &&
                store.Read().Record?.Operation == Operation.Mounted &&
                backend.Calls.Last() == VaultCommand.Lock);
            backend.Handle = null;
            Check("用户确认且实时身份一致时正常卸载，再清缓存",
                await recovered.Lock(Identity) && recovered.View.Status == VaultStatus.Locked &&
                backend.Calls.TakeLast(2).SequenceEqual([VaultCommand.Lock, VaultCommand.Wipe]) &&
                store.Read().Record?.Mount is null);
            Check("正常退出删除恢复记录", recovered.TryClose() && store.Read() == (null, false));

            var idleBackend = new Fake();
            var idleVault = new VaultController(idleBackend, NewStore(), RuntimeToken);
            await idleVault.Unlock();
            await idleVault.Tick(299999, 5);
            bool tooEarly = idleBackend.Calls.Contains(VaultCommand.Lock);
            await idleVault.Tick(300000, 5);
            Check("默认 5 分钟阈值：299999 毫秒不锁，300000 毫秒正常锁定",
                !tooEarly && idleVault.View.Status == VaultStatus.Locked && idleBackend.Calls.Count(c => c == VaultCommand.Lock) == 1);

            var staleStore = NewStore();
            var staleBackend = new Fake();
            await new VaultController(staleBackend, staleStore, RuntimeToken).Unlock();
            staleBackend.Drive = Free;
            var afterBoot = new VaultController(staleBackend, staleStore, RuntimeToken);
            Check("模拟重启后挂载已消失：恢复为已上锁并清除旧挂载", afterBoot.View.Status == VaultStatus.Locked &&
                afterBoot.View.Message.Contains("恢复检查完成") && staleStore.Read().Record?.Mount is null);

            var rebootStore = NewStore();
            var rebootBackend = new Fake();
            await new VaultController(rebootBackend, rebootStore, RuntimeToken).Unlock();
            var rebootVault = new VaultController(rebootBackend, rebootStore, Guid.NewGuid());
            Check("模拟 Windows 重启：即使新挂载的编号和 GUID 碰巧相同也不继承旧归属",
                rebootVault.View.Status == VaultStatus.Unknown && !rebootVault.View.CanLock &&
                !await rebootVault.Lock(Identity) && !rebootBackend.Calls.Contains(VaultCommand.Lock));

            var corruptStore = NewStore();
            Directory.CreateDirectory(Path.GetDirectoryName(corruptStore.SettingsPath)!);
            File.WriteAllText(Path.Combine(Path.GetDirectoryName(corruptStore.SettingsPath)!, "recovery-v2.json"), "{\"truncated\":");
            var corruptBackend = new Fake { Drive = Mounted };
            var corruptVault = new VaultController(corruptBackend, corruptStore, RuntimeToken);
            Check("损坏记录不能授权卸载，即使驱动匹配目标路径",
                corruptVault.View.Status == VaultStatus.Unknown && !corruptVault.View.CanLock &&
                !await corruptVault.Lock(Identity) && corruptBackend.Calls.Count == 0);

            var changedBackend = new Fake();
            var changedStore = NewStore();
            await new VaultController(changedBackend, changedStore, RuntimeToken).Unlock();
            var changedVault = new VaultController(changedBackend, changedStore, RuntimeToken);
            var approval = changedVault.RecoveryCandidate;
            int probes = 0;
            changedBackend.Inspect = () => ++probes == 1 ? Mounted : new(true, new(43, Identity.Guid));
            Check("用户确认后盘符被相同容器重新挂载：新编号阻止卸载",
                approval is not null && !await changedVault.Lock(approval) && !changedBackend.Calls.Contains(VaultCommand.Lock));

            var profileBackend = new Fake();
            var profileStore = NewStore();
            await new VaultController(profileBackend, profileStore, RuntimeToken).Unlock();
            var differentStore = new RecoveryStore(Path.GetDirectoryName(profileStore.SettingsPath)!, @"C:\Vaults\other.hc");
            var changedProfile = new VaultController(profileBackend, differentStore, RuntimeToken);
            Check("更换容器配置不能继承旧恢复记录",
                changedProfile.View.Status == VaultStatus.Unknown && !changedProfile.View.CanLock &&
                !await changedProfile.Lock(Identity) && !profileBackend.Calls.Contains(VaultCommand.Lock));

            var failedBackend = new Fake();
            var failedStore = NewStore();
            var failedVault = new VaultController(failedBackend, failedStore, RuntimeToken);
            await failedVault.Unlock();
            failedBackend.Handle = _ => Task.FromResult(0);
            Check("即使命令返回成功，O: 未消失也不清缓存、不记录为已上锁",
                !await failedVault.Lock() && failedVault.View.Status == VaultStatus.Failed &&
                failedStore.Read().Record?.Mount == Identity &&
                failedBackend.Calls.Last() == VaultCommand.Lock);
            Check("保留 V1 官方命令，禁用密码和强制参数",
                Commands.Mount(SampleContainer).SequenceEqual(["/q", "/v", SampleContainer, "/l", "O", "/c", "n", "/h", "n"]) &&
                Commands.Unmount.SequenceEqual(["/q", "/s", "/u", "O"]) &&
                Commands.Wipe.SequenceEqual(["/q", "/w"]));
        }
    }
}










