using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace MultiRobloxInstance.Services;

public sealed record RobloxClientSnapshot(int ProcessId, DateTime? StartedAtUtc, string? ExecutablePath, long? CreationFileTimeUtc)
{
    public bool CanClose => StartedAtUtc.HasValue && CreationFileTimeUtc.HasValue && RobloxProcessService.IsRobloxProcessPath(ExecutablePath);
    public string StartedAtLocal => StartedAtUtc?.ToLocalTime().ToString("g") ?? "Details unavailable";
}

public static class RobloxProcessService
{
    public static IReadOnlyList<RobloxClientSnapshot> GetActiveClients()
    {
        var clients = new List<RobloxClientSnapshot>();

        foreach (Process process in Process.GetProcessesByName("RobloxPlayerBeta"))
        {
            using (process)
            {
                int processId;
                try
                {
                    processId = process.Id;
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or UnauthorizedAccessException or NotSupportedException)
                {
                    continue;
                }

                DateTime? startedAtUtc = null;
                long? creationFileTimeUtc = null;
                string? executablePath = null;

                try
                {
                    startedAtUtc = process.StartTime.ToUniversalTime();
                    creationFileTimeUtc = startedAtUtc.Value.ToFileTimeUtc();
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or UnauthorizedAccessException or NotSupportedException)
                {
                }

                try
                {
                    executablePath = process.MainModule?.FileName;
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or UnauthorizedAccessException or NotSupportedException)
                {
                }

                clients.Add(new RobloxClientSnapshot(processId, startedAtUtc, executablePath, creationFileTimeUtc));
            }
        }

        return clients.OrderByDescending(client => client.StartedAtUtc).ToArray();
    }

    public static bool TryClose(RobloxClientSnapshot client, out string message)
    {
        if (client.CreationFileTimeUtc is not long creationFileTimeUtc || !client.CanClose || client.ExecutablePath is not string executablePath)
        {
            message = "Windows could not verify that process as a Roblox desktop client. It was not closed.";
            return false;
        }

        return TryTerminateProcessByHandle(client.ProcessId, creationFileTimeUtc, executablePath, null, out message);
    }

    public static bool IsSupportedClientPath(string? executablePath, string? installationRoot = null)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return false;
        }

        try
        {
            string root = installationRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox");
            string normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root)) + Path.DirectorySeparatorChar;
            string normalizedExecutable = Path.GetFullPath(executablePath);
            return normalizedExecutable.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    public static bool IsRobloxProcessPath(string? executablePath, string? installationRoot = null)
    {
        return IsSupportedClientPath(executablePath, installationRoot) &&
               string.Equals(Path.GetFileName(executablePath), "RobloxPlayerBeta.exe", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool TryTerminateProcessByHandle(int processId, long expectedCreationFileTimeUtc, string executablePath, string? installationRoot, out string message)
    {
        const uint processTerminate = 0x0001;
        const uint synchronize = 0x00100000;
        const uint processQueryLimitedInformation = 0x1000;
        const uint waitObject0 = 0x00000000;
        const uint waitTimeout = 0x00000102;

        if (processId <= 0 || !IsSupportedClientPath(executablePath, installationRoot))
        {
            message = "Windows could not verify that process as the expected client.";
            return false;
        }

        using SafeProcessHandle process = OpenProcess(processTerminate | synchronize | processQueryLimitedInformation, false, (uint)processId);
        if (process.IsInvalid)
        {
            message = Win32Message("open the client process");
            return false;
        }

        if (!GetProcessTimes(process, out NativeFileTime creationTime, out _, out _, out _))
        {
            message = Win32Message("verify the client process");
            return false;
        }

        long actualCreationFileTimeUtc = ((long)creationTime.HighDateTime << 32) | creationTime.LowDateTime;
        if (actualCreationFileTimeUtc != expectedCreationFileTimeUtc)
        {
            message = "That process ID no longer belongs to the same client.";
            return false;
        }

        if (!TryGetImagePath(process, out string actualExecutablePath) ||
            !IsSupportedClientPath(actualExecutablePath, installationRoot) ||
            !PathsEqual(actualExecutablePath, executablePath))
        {
            message = "Windows could not verify the client executable. It was not closed.";
            return false;
        }

        if (!TerminateProcess(process, 0))
        {
            message = Win32Message("close the client process");
            return false;
        }

        uint waitResult = WaitForSingleObject(process, 5000);
        if (waitResult == waitObject0)
        {
            message = "The Roblox client was closed.";
            return true;
        }

        message = waitResult == waitTimeout ? "The client did not exit within five seconds." : Win32Message("wait for the client to exit");
        return false;
    }

    private static bool TryGetImagePath(SafeProcessHandle process, out string executablePath)
    {
        var buffer = new StringBuilder(32768);
        uint size = (uint)buffer.Capacity;
        if (!QueryFullProcessImageName(process, 0, buffer, ref size))
        {
            executablePath = string.Empty;
            return false;
        }

        executablePath = buffer.ToString();
        return true;
    }

    private static bool PathsEqual(string first, string second)
    {
        try
        {
            return string.Equals(Path.GetFullPath(first), Path.GetFullPath(second), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException)
        {
            return false;
        }
    }

    private static string Win32Message(string operation)
    {
        return $"Windows could not {operation}: {new Win32Exception(Marshal.GetLastWin32Error()).Message}";
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeFileTime
    {
        public uint LowDateTime;
        public uint HighDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint desiredAccess, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetProcessTimes(SafeProcessHandle process, out NativeFileTime creationTime, out NativeFileTime exitTime, out NativeFileTime kernelTime, out NativeFileTime userTime);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder executablePath, ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);
}
