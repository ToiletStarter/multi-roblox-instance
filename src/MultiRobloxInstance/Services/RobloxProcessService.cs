using System.ComponentModel;
using System.Diagnostics;
using System.IO;

namespace MultiRobloxInstance.Services;

public sealed record RobloxClientSnapshot(int ProcessId, DateTime? StartedAtUtc, string? ExecutablePath)
{
    public bool CanClose => StartedAtUtc.HasValue && RobloxProcessService.IsSupportedClientPath(ExecutablePath);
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
                string? executablePath = null;

                try
                {
                    startedAtUtc = process.StartTime.ToUniversalTime();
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

                clients.Add(new RobloxClientSnapshot(processId, startedAtUtc, executablePath));
            }
        }

        return clients.OrderByDescending(client => client.StartedAtUtc).ToArray();
    }

    public static bool TryClose(RobloxClientSnapshot client, out string message)
    {
        if (client.StartedAtUtc is not DateTime expectedStartTime || !IsSupportedClientPath(client.ExecutablePath))
        {
            message = "Windows could not verify that process as a Roblox desktop client. It was not closed.";
            return false;
        }

        try
        {
            using Process process = Process.GetProcessById(client.ProcessId);
            string? executablePath = process.MainModule?.FileName;
            if (process.ProcessName != "RobloxPlayerBeta" ||
                process.StartTime.ToUniversalTime() != expectedStartTime ||
                !IsSupportedClientPath(executablePath) ||
                !string.Equals(executablePath, client.ExecutablePath, StringComparison.OrdinalIgnoreCase))
            {
                message = "That client has already exited or its process ID has changed.";
                return false;
            }

            process.Kill();
            if (process.WaitForExit(5000))
            {
                message = "The Roblox client was closed.";
                return true;
            }

            message = "The client did not exit within five seconds.";
            return false;
        }
        catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            message = "Windows could not close that client. It may already have exited or require different permissions.";
            return false;
        }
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
}
