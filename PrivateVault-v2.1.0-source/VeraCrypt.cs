using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace PrivateVault;

internal static class Native {
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] internal static extern uint QueryDosDevice(string name, StringBuilder target, int size);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] internal static extern bool GetVolumeNameForVolumeMountPoint(string mount, StringBuilder name, int length);
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] internal static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError=true)] internal static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[]? input, int inputSize, byte[] output, int outputSize, out int returned, IntPtr overlapped);
    [StructLayout(LayoutKind.Sequential)] internal struct LASTINPUTINFO { public uint size; public uint time; }
    [DllImport("user32.dll", SetLastError=true)] internal static extern bool GetLastInputInfo(ref LASTINPUTINFO info);
    private const int DriveNumber = 'O' - 'A';
    [DllImport("kernel32.dll", SetLastError=true)]
    private static extern uint GetLogicalDrives();

    internal static bool? Occupied()
    {
        uint drives = GetLogicalDrives();
        if (drives == 0) return null;
        if ((drives & (1u << DriveNumber)) != 0)
            return true;

        var target = new StringBuilder(1024);
        if (QueryDosDevice("O:", target, target.Capacity) != 0) return true;
        return Marshal.GetLastWin32Error() == 2 ? false : null;
    }
    // The driver can list a mounted container even when its DOS drive mapping is missing.
    internal static bool? TargetAbsent(string container)
    {
        using var driver = CreateFile(@"\\.\VeraCrypt", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (driver.IsInvalid) return null;
        var version = new byte[4];
        if (!DeviceIoControl(driver, 0x222004, null, 0, version, 4, out int count, IntPtr.Zero) ||
            count != 4 || BitConverter.ToInt32(version) != 0x0126) return null;
        var list = new byte[4 + 26 * (520 + 66 + 64 + 8 + 12)];
        if (!DeviceIoControl(driver, 0x222018, list, list.Length, list, list.Length, out count, IntPtr.Zero)
            || count != list.Length) return null;
        return ListIsClear(list, container);
    }

    internal static bool ListIsClear(byte[] list, string container)
    {
        uint mask = BitConverter.ToUInt32(list);
        if ((mask & (1u << DriveNumber)) != 0) return false;
        for (int i = 0; i < 26; i++)
        {
            if ((mask & (1u << i)) == 0) continue;
            string path = Encoding.Unicode.GetString(list, 4 + i * 520, 520).Split('\0')[0];
            if (path.StartsWith(@"\??\", StringComparison.Ordinal) || path.StartsWith(@"\\?\", StringComparison.Ordinal))
                path = path[4..];
            if (string.Equals(path, container, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    // Read-only TC_IOCTL_IS_ANY_VOLUME_MOUNTED (1.26.31 Apidrvr.h).
    internal static bool? AnyMounted()
    {
        using var driver = CreateFile(@"\\.\VeraCrypt", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (driver.IsInvalid) return null;
        var response = new byte[4];
        return DeviceIoControl(driver, 0x222028, null, 0, response, response.Length, out int count, IntPtr.Zero)
            && count == response.Length ? BitConverter.ToInt32(response) != 0 : null;
    }

    internal static string? VolumeGuid() { var b=new StringBuilder(128); return GetVolumeNameForVolumeMountPoint(@"O:\",b,b.Capacity)?b.ToString():null; }
    internal static long? IdleMilliseconds() { var i=new LASTINPUTINFO{size=(uint)Marshal.SizeOf<LASTINPUTINFO>()}; return GetLastInputInfo(ref i)?unchecked((uint)Environment.TickCount-i.time):null; }
    // VeraCrypt 1.26.31, packed VOLUME_PROPERTIES_STRUCT in Apidrvr.h.
    // The driver assigns a new uniqueId to each mount. A Windows volume GUID
    // alone cannot distinguish ejection and reattachment of the same volume.
    internal static (int Id, string Guid)? VerifiedMount(string container)
    {
        var target = new StringBuilder(1024);
        if (QueryDosDevice("O:", target, target.Capacity) == 0 ||
            !string.Equals(target.ToString().Split('\0')[0], @"\Device\VeraCryptVolumeO", StringComparison.OrdinalIgnoreCase))
            return null;

        var guid = VolumeGuid();
        if (guid is null)
            return null;

        using var driver = CreateFile(@"\\.\VeraCrypt", 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
        if (driver.IsInvalid)
            return null;

        var version = new byte[4];
        if (!DeviceIoControl(driver, 0x222004, null, 0, version, version.Length, out int count, IntPtr.Zero) ||
            count != version.Length || BitConverter.ToInt32(version) != 0x0126)
            return null;

        var properties = new byte[706];
        BitConverter.TryWriteBytes(properties.AsSpan(), DriveNumber);
        if (!DeviceIoControl(driver, 0x22201C, properties, properties.Length, properties, properties.Length, out count, IntPtr.Zero) ||
            count != properties.Length || BitConverter.ToInt32(properties) != DriveNumber)
            return null;

        string path = Encoding.Unicode.GetString(properties, 8, 520).Split('\0')[0];
        if (path.StartsWith(@"\??\", StringComparison.Ordinal) || path.StartsWith(@"\\?\", StringComparison.Ordinal))
            path = path[4..];
        return string.Equals(path, container, StringComparison.OrdinalIgnoreCase)
            ? (BitConverter.ToInt32(properties, 4), guid)
            : null;
    }
}
internal static class Commands {
    internal static string[] Mount(string container) => ["/q", "/v", container, "/l", "O", "/c", "n", "/h", "n"];
    internal static readonly string[] Unmount = ["/q", "/s", "/u", "O"];
    internal static readonly string[] Wipe = ["/q", "/w"];
    internal static async Task<int> Run(string exe, string[] args) { var p=new ProcessStartInfo(exe){UseShellExecute=false}; foreach(var arg in args)p.ArgumentList.Add(arg); using var process=Process.Start(p)??throw new InvalidOperationException("无法启动 VeraCrypt。"); await process.WaitForExitAsync(); return process.ExitCode; }
}




