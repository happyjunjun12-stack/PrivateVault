using System.Text.Json;
using Microsoft.Win32;

namespace PrivateVault;

internal enum Operation { Idle, Unlocking, Locking, Mounted }
internal sealed record MountIdentity(int Id, string Guid);
internal sealed record RecoveryRecord(Guid SessionId, string Container, string Drive, Operation Operation,
    MountIdentity? Mount, DateTimeOffset? ConfirmedAt, DateTimeOffset UpdatedAt, Guid? RuntimeToken);

internal sealed class RecoveryStore(string directory, string container)
{
    private string StatePath => Path.Combine(directory, "recovery-v2.json");
    // Volatile HKCU state survives an app crash but disappears when the hive unloads.
    // Without a matching token a record can describe a mount but cannot authorize it.
    internal static Guid? ReadRuntimeToken()
    {
        try
        {
            using var process = System.Diagnostics.Process.GetCurrentProcess();
            using var key = Registry.CurrentUser.CreateSubKey(
                $@"Software\PrivateVaultOpenSource-Runtime-{process.SessionId}", true, RegistryOptions.Volatile);
            if (key is null) return null;
            if (Guid.TryParse(key.GetValue("Token") as string, out var existing)) return existing;
            var token = Guid.NewGuid();
            key.SetValue("Token", token.ToString("D"), RegistryValueKind.String);
            return token;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    internal string Container { get; } = Path.GetFullPath(container);
    internal string SettingsPath => Path.Combine(directory, "settings.txt");

    internal (RecoveryRecord? Record, bool Damaged) Read()
    {
        try
        {
            using var stream = File.OpenRead(StatePath);
            if (stream.Length > 8192) return (null, true);
            var record = JsonSerializer.Deserialize<RecoveryRecord>(stream);
            if (record is null || record.SessionId == Guid.Empty || !Enum.IsDefined(record.Operation) ||
                record.UpdatedAt == default || record.Drive != "O:" ||
                !string.Equals(record.Container, Container, StringComparison.OrdinalIgnoreCase) ||
                (record.Mount is not null && (record.ConfirmedAt is null || string.IsNullOrWhiteSpace(record.Mount.Guid))) ||
                (record.Operation is Operation.Mounted or Operation.Locking && record.Mount is null) ||
                (record.Operation is Operation.Idle or Operation.Unlocking && record.Mount is not null))
                return (null, true);
            return (record, false);
        }
        catch (FileNotFoundException) { return (null, false); }
        catch (DirectoryNotFoundException) { return (null, false); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log("recovery-read-failed", ex.HResult);
            return (null, true);
        }
    }

    internal void Write(RecoveryRecord record)
    {
        Directory.CreateDirectory(directory);
        var temp = StatePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, record);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, StatePath, overwrite: true);
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    internal void Clear() => File.Delete(StatePath);

    internal void Log(string eventName, int? code = null)
    {
        try
        {
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, "private-vault-v2.log");
            if (File.Exists(path) && new FileInfo(path).Length > 262144)
                File.Move(path, path + ".previous", overwrite: true);
            File.AppendAllText(path, $"{DateTimeOffset.Now:O} {eventName} {code}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}


