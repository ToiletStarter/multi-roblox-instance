using MultiRobloxInstance.Services;
using System.Diagnostics;
using System.Threading;

if (args.Length == 1 && args[0] == "--hold")
{
    Thread.Sleep(Timeout.Infinite);
    return;
}

var root = Path.Combine(Path.GetTempPath(), "multi-instance-checks-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(root);
var cookiePath = Path.Combine(root, "RobloxCookies.dat");
File.WriteAllBytes(cookiePath, []);
var mutexName = "Local\\MultiInstanceChecks-" + Guid.NewGuid().ToString("N");
var installRoot = Path.Combine(root, "RobloxInstall");
var acceptedPath = Path.Combine(installRoot, "Versions", "version-test", "RobloxPlayerBeta.exe");
var rejectedPath = Path.Combine(root, "RobloxPlayerBeta.exe");
Directory.CreateDirectory(Path.GetDirectoryName(acceptedPath)!);
File.WriteAllBytes(acceptedPath, []);
File.WriteAllBytes(rejectedPath, []);

try
{
    Require(RobloxProcessService.IsSupportedClientPath(acceptedPath, installRoot), "A client executable inside the Roblox install should be accepted.");
    Require(RobloxProcessService.IsRobloxProcessPath(acceptedPath, installRoot), "The expected Roblox executable name should be accepted.");
    Require(!RobloxProcessService.IsSupportedClientPath(rejectedPath, installRoot), "A same-named executable outside the Roblox install must be rejected.");
    Require(!RobloxProcessService.IsRobloxProcessPath(Path.Combine(installRoot, "Versions", "version-test", "Other.exe"), installRoot), "A different executable inside the Roblox install must be rejected.");
    Require(!new RobloxClientSnapshot(123, null, null, null).CanClose, "A client with unreadable identity details must not be closeable.");

    var childStartInfo = new ProcessStartInfo(Environment.ProcessPath!, "--hold")
    {
        UseShellExecute = false,
        CreateNoWindow = true
    };
    using Process child = Process.Start(childStartInfo) ?? throw new InvalidOperationException("The test child did not start.");
    string childPath = child.MainModule?.FileName ?? throw new InvalidOperationException("The test child path could not be read.");
    string childRoot = Path.GetDirectoryName(childPath) ?? throw new InvalidOperationException("The test child directory could not be read.");
    long childCreationTime = child.StartTime.ToUniversalTime().ToFileTimeUtc();

    try
    {
        Require(!RobloxProcessService.TryTerminateProcessByHandle(child.Id, childCreationTime + 10_000_000, childPath, childRoot, out _), "A mismatched creation time must not terminate a process.");
        Require(!child.HasExited, "The test child should remain alive after a mismatched creation-time check.");
        Require(RobloxProcessService.TryTerminateProcessByHandle(child.Id, childCreationTime, childPath, childRoot, out string terminationMessage), terminationMessage);
        Require(child.HasExited, "The verified test child should be terminated through the opened process handle.");
    }
    finally
    {
        if (!child.HasExited)
        {
            child.Kill();
            child.WaitForExit();
        }
    }

    using var first = new MultiInstanceCoordinator(mutexName, cookiePath);

    Require(first.TryEnable(out bool firstCookieLock, out string firstMessage), firstMessage);
    Require(firstCookieLock, "The cookie compatibility file should be locked when present.");
    Require(first.IsEnabled, "The first coordinator should remain active.");

    bool secondAcquiredLock = true;
    string secondMessage = string.Empty;
    var contender = new Thread(() =>
    {
        using var second = new MultiInstanceCoordinator(mutexName, cookiePath);
        secondAcquiredLock = second.TryEnable(out _, out secondMessage);
    });
    contender.Start();
    contender.Join();
    Require(!secondAcquiredLock, secondMessage);


    try
    {
        using var competingStream = new FileStream(cookiePath, FileMode.Open, FileAccess.Read, FileShare.None);
        throw new InvalidOperationException("The cookie file should remain exclusively locked.");
    }
    catch (IOException)
    {
    }

    first.Disable();
    bool reacquiredLock = false;
    bool reacquiredCookieLock = false;
    var successor = new Thread(() =>
    {
        using var second = new MultiInstanceCoordinator(mutexName, cookiePath);
        reacquiredLock = second.TryEnable(out reacquiredCookieLock, out secondMessage);
        second.Disable();
    });
    successor.Start();
    successor.Join();
    Require(reacquiredLock, secondMessage);
    Require(reacquiredCookieLock, "The next coordinator should acquire the cookie lock after release.");

    var threadBound = new MultiInstanceCoordinator("Local\\MultiInstanceThreadBound-" + Guid.NewGuid().ToString("N"), cookiePath);
    Require(threadBound.TryEnable(out _, out string threadBoundMessage), threadBoundMessage);
    Exception? releaseError = null;
    var wrongThread = new Thread(() =>
    {
        try
        {
            threadBound.Disable();
        }
        catch (Exception exception)
        {
            releaseError = exception;
        }
    });
    wrongThread.Start();
    wrongThread.Join();

    try
    {
        Require(releaseError is ApplicationException, "Releasing the mutex from another thread must be rejected.");
        Require(threadBound.IsEnabled, "A rejected cross-thread release must preserve the active state.");
    }
    finally
    {
        threadBound.Disable();
    }

    string incompatibleMutexName = "Local\\MultiInstanceIncompatibleMutex-" + Guid.NewGuid().ToString("N");
    using (var incompatibleEvent = new EventWaitHandle(false, EventResetMode.ManualReset, incompatibleMutexName))
    using (var incompatibleCoordinator = new MultiInstanceCoordinator(incompatibleMutexName, cookiePath))
    {
        Require(!incompatibleCoordinator.TryEnable(out _, out _), "The coordinator must fail closed when another kernel-object type already owns the name.");
        Require(!incompatibleCoordinator.IsEnabled, "A failed activation must leave no active lock state.");
    }

    using var recovered = new MultiInstanceCoordinator(incompatibleMutexName, cookiePath);
    Require(recovered.TryEnable(out bool recoveredCookieLock, out string recoveredMessage), recoveredMessage);
    Require(recoveredCookieLock, "A failed activation must release its primary mutex.");
    recovered.Disable();

    Console.WriteLine("All lock lifecycle checks passed.");
}
finally
{
    Directory.Delete(root, true);
}

static void Require(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}
