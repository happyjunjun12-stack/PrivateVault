using System.Diagnostics;

namespace PrivateVault;

internal enum VaultStatus { Locked, Unlocked, Unlocking, Locking, Unknown, Failed }
internal enum VaultCommand { Unlock, Lock, Wipe }
internal sealed record DriveState(bool? Occupied, MountIdentity? Mount = null);
internal sealed record VaultView(VaultStatus Status, string Message, bool CanUnlock, bool CanOpen,
    bool CanLock, bool RecoveryLock, bool Busy, bool? Occupied);

internal interface IVaultBackend
{
    DriveState Probe();
    bool CanMount { get; }
    bool CanRun { get; }
    bool NativeOperationMayBeRunning { get; }
    Task<int> Run(VaultCommand command);
}

internal sealed class VeraCryptBackend(VaultProfile profile) : IVaultBackend
{
    internal string Executable => profile.VeraCryptPath;
    public bool CanRun => File.Exists(Executable);
    public bool CanMount => CanRun && File.Exists(profile.ContainerPath);
    public bool NativeOperationMayBeRunning => IsVeraCryptRunning() != false;
    public DriveState Probe()
    {
        var occupied = Native.Occupied();
        if (occupied == false && Native.TargetAbsent(profile.ContainerPath) != true)
            return new(null);
        var mount = occupied == true ? Native.VerifiedMount(profile.ContainerPath) : null;
        return new(occupied, mount is { } value ? new(value.Id, value.Guid) : null);
    }

    public Task<int> Run(VaultCommand command) => Commands.Run(
        Executable,
        command switch
        {
            VaultCommand.Unlock => Commands.Mount(profile.ContainerPath),
            VaultCommand.Lock => Commands.Unmount,
            VaultCommand.Wipe => Commands.Wipe,
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        });

    internal static string StartupDiagnostic() =>
        $"startup-veracrypt-process-{IsVeraCryptRunning()?.ToString().ToLowerInvariant() ?? "unknown"} " +
        $"driver-volumes-{Native.AnyMounted()?.ToString().ToLowerInvariant() ?? "unknown"}";

    private static bool? IsVeraCryptRunning()
    {
        try
        {
            var processes = Process.GetProcessesByName("VeraCrypt");
            foreach (var process in processes) process.Dispose();
            return processes.Length != 0;
        }
        catch (Exception) { return null; }
    }
}
internal sealed class VaultController
{
    private readonly IVaultBackend backend;
    private readonly RecoveryStore store;
    private readonly Guid? runtimeToken;
    private readonly Guid session = Guid.NewGuid();
    private DriveState drive = new(null);
    private Operation operation;
    private MountIdentity? owned;
    private MountIdentity? previous;
    private DateTimeOffset? confirmed;
    private bool journalReady;
    private bool attempted;
    private bool pendingNativeUnlock;
    private long? lastIdle;
    private string? notice;
    private string? failure;

    internal event Action? Changed;
    internal MountIdentity? RecoveryCandidate => previous is not null && previous == drive.Mount && drive.Occupied == true ? previous : null;
    private bool OwnsDrive => owned is not null && owned == drive.Mount && drive.Occupied == true;
    private bool Busy => operation is Operation.Unlocking or Operation.Locking;

    internal VaultController(IVaultBackend backend, RecoveryStore store, Guid? runtimeToken)
    {
        this.backend = backend;
        this.store = store;
        var (prior, damaged) = store.Read();
        this.runtimeToken = runtimeToken;
        previous = runtimeToken.HasValue && prior?.RuntimeToken == runtimeToken ? prior?.Mount : null;
        confirmed = prior?.ConfirmedAt;
        notice = damaged ? "恢复记录损坏或无法读取。请通过 VeraCrypt 核实挂载归属。" :
            prior is null ? null : "检测到上次程序异常退出，正在重新核实 O:。";
        pendingNativeUnlock = prior is { Operation: Operation.Unlocking } && backend.NativeOperationMayBeRunning;
        Refresh();
        if (!pendingNativeUnlock && prior is not null && drive.Occupied == false)
            notice = "保险箱已处于卸载状态，恢复检查完成。";
        else if (RecoveryCandidate is not null)
            notice = "检测到上次程序异常退出。当前挂载与恢复记录一致，请确认后锁定。";
        // Preserve an in-flight record when a previous process may still be finishing.
        if (pendingNativeUnlock || (prior is { Operation: Operation.Unlocking } && drive.Occupied is not false))
            Save(Operation.Unlocking, null);
        else
            Save(previous is null ? Operation.Idle : Operation.Mounted, previous);
    }

    internal VaultView View
    {
        get
        {
            var status = operation switch
            {
                Operation.Unlocking => VaultStatus.Unlocking,
                Operation.Locking => VaultStatus.Locking,
                _ when failure is not null => VaultStatus.Failed,
                _ when OwnsDrive || RecoveryCandidate is not null => VaultStatus.Unlocked,
                _ when !pendingNativeUnlock && drive.Occupied == false => VaultStatus.Locked,
                _ => VaultStatus.Unknown
            };
            var message = failure ?? (pendingNativeUnlock ? "上次保留了未完成的解锁操作。请关闭遗留的 VeraCrypt 密码窗口或退出 VeraCrypt，再重新检查状态。" : null) ?? (status == VaultStatus.Unknown
                ? (notice?.StartsWith("恢复记录", StringComparison.Ordinal) == true ? notice + " " : "") + "无法确认 O: 的挂载归属。请打开 VeraCrypt 核实。"
                : notice) ?? (status == VaultStatus.Unlocked ? "保险箱已挂载到 O:。" : "准备就绪。密码由 VeraCrypt 处理。");
            return new(status, message, !Busy && !pendingNativeUnlock && drive.Occupied == false, !Busy && OwnsDrive,
                !Busy && backend.CanRun && journalReady && (OwnsDrive || RecoveryCandidate is not null),
                RecoveryCandidate is not null, Busy, drive.Occupied);
        }
    }

    internal void Refresh(bool requested = false)
    {
        if (Busy) return;
        if (requested) failure = null;
        drive = backend.Probe();
        if (pendingNativeUnlock && requested && !backend.NativeOperationMayBeRunning)
        {
            pendingNativeUnlock = false;
            notice = drive.Occupied == false ? "保险箱已处于卸载状态，恢复检查完成。" : null;
            Save(Operation.Idle, null);
        }
        if (drive.Occupied == false)
        {
            if (owned is not null || previous is not null)
            {
                notice = "已确认 O: 不再挂载。";
                confirmed = null;
                Save(Operation.Idle, null);
            }
            owned = previous = null;
        }
        else if (drive.Mount is not null && (owned ?? previous) is { } recorded && drive.Mount != recorded)
        {
            owned = previous = null;
            confirmed = null;
            Save(Operation.Idle, null);
        }
        if (requested && !journalReady)
            Save((owned ?? previous) is null ? Operation.Idle : Operation.Mounted, owned ?? previous);
        Changed?.Invoke();
    }

    internal async Task<bool> Unlock()
    {
        if (Busy) return false;
        Refresh();
        if (Busy) return false;
        if (pendingNativeUnlock || drive.Occupied != false || !backend.CanMount)
        {
            Fail("无法解锁：O: 已占用、状态未知或找不到 VeraCrypt／容器。", "unlock-blocked");
            return false;
        }

        failure = null;
        operation = Operation.Unlocking;
        notice = "正在准备 VeraCrypt 密码窗口…";
        try
        {
            if (!Save(Operation.Unlocking, null)) return false;
            Changed?.Invoke();
            int wipe = await backend.Run(VaultCommand.Wipe);
            if (wipe != 0)
            {
                Fail("无法清除 VeraCrypt 密码缓存，已取消解锁。", "pre-unlock-cache-failed", wipe);
                return false;
            }
            if (backend.Probe().Occupied != false)
            {
                Fail("O: 在解锁前被占用或无法核实。", "unlock-drive-changed");
                return false;
            }
            notice = "请在 VeraCrypt 原生窗口输入密码…";
            Changed?.Invoke();
            int code = await backend.Run(VaultCommand.Unlock);
            drive = backend.Probe();
            if (code != 0 || drive.Occupied != true || drive.Mount is null)
            {
                Fail("解锁未确认。若 O: 已出现，请在 VeraCrypt 核实挂载。", "unlock-unconfirmed", code);
                return false;
            }
            owned = drive.Mount;
            confirmed = DateTimeOffset.UtcNow;
            attempted = false;
            notice = "保险箱已解锁。";
            store.Log("unlock-confirmed");
            return Save(Operation.Mounted, owned);
        }
        catch (Exception ex)
        {
            Fail("VeraCrypt 解锁操作失败。请重新检查状态。", "unlock-error", ex.HResult);
            return false;
        }
        finally
        {
            operation = Operation.Idle;
            Refresh();
        }
    }

    internal async Task<bool> Lock(MountIdentity? approval = null)
    {
        if (Busy) return false;
        Refresh();
        if (Busy) return false;
        var expected = approval is null ? (OwnsDrive ? owned : null) : (approval == RecoveryCandidate ? approval : null);
        if (expected is null || !backend.CanRun)
        {
            Fail("无法确认本次挂载，未执行卸载。请在 VeraCrypt 中核实。", "lock-blocked");
            return false;
        }

        operation = Operation.Locking;
        failure = null;
        notice = "正在尝试正常卸载 O:…";
        try
        {
            if (!Save(Operation.Locking, expected)) return false;
            Changed?.Invoke();
            var current = backend.Probe();
            if (current.Occupied != true || current.Mount != expected)
            {
                Fail("挂载身份已变化，已停止卸载。", "lock-identity-changed");
                return false;
            }
            int code = await backend.Run(VaultCommand.Lock);
            drive = backend.Probe();
            if (code != 0 || drive.Occupied != false)
            {
                Fail("未确认卸载成功。若 O: 仍挂载，请关闭占用文件的程序或标签页，再重试。", "lock-unconfirmed", code);
                if (drive.Occupied == true && drive.Mount == expected)
                    Save(Operation.Mounted, expected);
                return false;
            }

            owned = previous = null;
            confirmed = null;
            if (!Save(Operation.Idle, null)) return false;
            int wipe = await backend.Run(VaultCommand.Wipe);
            if (wipe != 0)
            {
                Fail("O: 已卸载，但清除缓存失败。请从 VeraCrypt 清除密码缓存。", "post-lock-cache-failed", wipe);
                return false;
            }
            notice = "保险箱已锁定，VeraCrypt 密码缓存已清除。";
            store.Log("lock-confirmed");
            return true;
        }
        catch (Exception ex)
        {
            Fail("锁定操作未完成。请重新检查 O:。", "lock-error", ex.HResult);
            return false;
        }
        finally
        {
            operation = Operation.Idle;
            Refresh();
        }
    }

    internal async Task Tick(long? idle, int minutes)
    {
        Refresh();
        if (idle is null) return;
        if (lastIdle is { } last && idle < last) attempted = false;
        lastIdle = idle;
        if (Busy || attempted || !OwnsDrive || !journalReady || idle < minutes * 60000L) return;
        attempted = true;
        await Lock();
    }

    internal bool TryClose()
    {
        Refresh();
        if (Busy || pendingNativeUnlock || drive.Occupied != false) return false;
        try { store.Clear(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { store.Log("journal-clear-error", ex.HResult); }
        return true;
    }

    internal void ExternalNotice(string message)
    {
        notice = message;
        Refresh(requested: true);
    }

    private bool Save(Operation phase, MountIdentity? identity)
    {
        try
        {
            store.Write(new(session, store.Container, "O:", phase, identity,
                identity is null ? null : confirmed, DateTimeOffset.UtcNow, runtimeToken));
            return journalReady = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            journalReady = false;
            Fail("无法保存安全恢复记录。请检查本地配置目录，再重新检查状态。", "journal-write-error", ex.HResult);
            return false;
        }
    }

    private void Fail(string message, string eventName, int? code = null)
    {
        failure = message;
        store.Log(eventName, code);
        Changed?.Invoke();
    }
}





