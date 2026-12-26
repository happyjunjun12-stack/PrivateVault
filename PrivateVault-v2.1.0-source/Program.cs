namespace PrivateVault;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args is ["--self-test", var report])
            return SelfTests.Run(report);

        using var mutex = new Mutex(true, @"Local\PrivateVault-OpenSource-O", out bool created);
        if (!created)
        {
            MessageBox.Show("私人保险箱已在运行。请先安全退出正在运行的版本。", "私人保险箱");
            return 1;
        }

        ApplicationConfiguration.Initialize();
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PrivateVaultOpenSource");
        var profileFile = Path.Combine(directory, "profile.json");
        RecoveryStore? store = null;
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
        try
        {
            var profile = VaultProfile.Read(profileFile);
            if (profile is null || args is ["--configure"])
            {
                // Preserve recovery until O: is confirmed free.
                if (Native.Occupied() != false)
                {
                    MessageBox.Show("配置前请确认 O: 已安全卸载并且空闲。", "私人保险箱");
                    return 1;
                }
                profile = VaultProfile.Choose(profile);
                if (profile is null) return 0;
                profile.Save(profileFile);
            }

            store = new RecoveryStore(directory, profile.ContainerPath);
            store.Log(VeraCryptBackend.StartupDiagnostic());
            var backend = new VeraCryptBackend(profile);
            using var form = new VaultForm(new VaultController(backend, store, RecoveryStore.ReadRuntimeToken()), store, backend.Executable);
            Application.Run(form);
            return 0;
        }
        catch (Exception ex)
        {
            store?.Log("unexpected-exit", ex.HResult);
            MessageBox.Show("程序遇到异常。请通过 VeraCrypt 检查 O:，或重新启动私人保险箱进行恢复检查。",
                "私人保险箱", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}


