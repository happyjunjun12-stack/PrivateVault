using System.Text.Json;

namespace PrivateVault;

internal sealed record VaultProfile(string VeraCryptPath, string ContainerPath)
{
    internal static VaultProfile? ValidatePaths(string executable, string container)
    {
        if (!TryLocalPath(executable, out var exe) || !TryLocalPath(container, out var volume) ||
            !string.Equals(Path.GetFileName(exe), "VeraCrypt.exe", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(exe, volume, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Path.GetPathRoot(volume), @"O:\", StringComparison.OrdinalIgnoreCase))
            return null;
        return new(exe, volume);
    }

    private static bool TryLocalPath(string input, out string path)
    {
        path = "";
        if (string.IsNullOrWhiteSpace(input) || input.Length < 4 || !char.IsAsciiLetter(input[0]) ||
            input[1] != ':' || input[2] != '\\' || input.AsSpan(2).Contains(':'))
            return false;
        try
        {
            path = Path.GetFullPath(input);
            return !Path.EndsInDirectorySeparator(path);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException) { return false; }
    }

    internal static VaultProfile? Read(string file)
    {
        try
        {
            using var input = File.OpenRead(file);
            if (input.Length > 16384) return null;
            var profile = JsonSerializer.Deserialize<VaultProfile>(input);
            return profile is null ? null : ValidatePaths(profile.VeraCryptPath, profile.ContainerPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    internal void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew))
            {
                JsonSerializer.Serialize(stream, this, new JsonSerializerOptions { WriteIndented = true });
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, file, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    internal static VaultProfile? Choose(VaultProfile? saved)
    {
        MessageBox.Show("请先选择从 VeraCrypt 官网获取的 VeraCrypt.exe，再选择自己已有的加密容器。\n\n配置过程不会挂载卷，也不需要密码。",
            "首次配置 · 私人保险箱", MessageBoxButtons.OK, MessageBoxIcon.Information);
        using var executable = new OpenFileDialog { Title = "选择 VeraCrypt.exe",
            Filter = "VeraCrypt.exe|VeraCrypt.exe", FileName = saved?.VeraCryptPath ?? "",
            CheckFileExists = true, DereferenceLinks = true, RestoreDirectory = true };
        using var container = new OpenFileDialog { Title = "选择已有的 VeraCrypt 容器",
            Filter = "容器文件（包括无扩展名）|*.*", FileName = saved?.ContainerPath ?? "",
            CheckFileExists = true, DereferenceLinks = true, RestoreDirectory = true };

        while (executable.ShowDialog() == DialogResult.OK && container.ShowDialog() == DialogResult.OK)
        {
            var profile = ValidatePaths(executable.FileName, container.FileName);
            if (profile is not null && File.Exists(profile.VeraCryptPath) && File.Exists(profile.ContainerPath))
                return profile;
            MessageBox.Show("请选择位于本机盘符下的 VeraCrypt.exe 和现有容器文件。容器不能放在目标 O: 盘。",
                "无法保存配置", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        return null;
    }
}
