using System.ComponentModel;
using System.Diagnostics;

namespace MultiRobloxInstance.Services;

public sealed record RobloxClientSnapshot(int ProcessId, DateTime StartedAtUtc)
{
    public string StartedAtLocal => StartedAtUtc.ToLocalTime().ToString("g");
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
                try
                {
                    clients.Add(new RobloxClientSnapshot(process.Id, process.StartTime.ToUniversalTime()));
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception or UnauthorizedAccessException or NotSupportedException)
                {
                }
            }
        }

        return clients.OrderByDescending(client => client.StartedAtUtc).ToArray();
    }

    public static bool TryClose(RobloxClientSnapshot client, out string message)
    {
        try
        {
            using Process process = Process.GetProcessById(client.ProcessId);
            if (process.ProcessName != "RobloxPlayerBeta" || process.StartTime.ToUniversalTime() != client.StartedAtUtc)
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
}
