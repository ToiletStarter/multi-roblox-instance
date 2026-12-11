using System.IO;
using System.Threading;

namespace MultiRobloxInstance.Services;

public sealed class MultiInstanceCoordinator : IDisposable
{
    private readonly string _mutexName;
    private readonly string _cookieFilePath;
    private Mutex? _mutex;
    private FileStream? _cookieLock;
    private bool _ownsMutex;

    public MultiInstanceCoordinator()
        : this(
            "ROBLOX_singletonMutex",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "LocalStorage", "RobloxCookies.dat"))
    {
    }

    public MultiInstanceCoordinator(string mutexName, string cookieFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(mutexName);
        ArgumentException.ThrowIfNullOrWhiteSpace(cookieFilePath);
        _mutexName = mutexName;
        _cookieFilePath = cookieFilePath;
    }

    public bool IsEnabled => _mutex is not null;

    public bool TryEnable(out bool cookieLockAcquired, out string message)
    {
        cookieLockAcquired = false;
        message = string.Empty;

        if (IsEnabled)
        {
            cookieLockAcquired = _cookieLock is not null;
            message = "Multi-instance mode is already enabled.";
            return true;
        }

        Mutex? mutex = null;
        FileStream? cookieLock = null;
        var ownsMutex = false;

        try
        {
            mutex = new Mutex(false, _mutexName);
            ownsMutex = TryAcquire(mutex);

            if (!ownsMutex)
            {
                message = "Another process already owns the Roblox instance lock.";
                mutex.Dispose();
                return false;
            }

            try
            {
                cookieLock = new FileStream(_cookieFilePath, FileMode.Open, FileAccess.Read, FileShare.None);
                cookieLockAcquired = true;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                message = "Multi-instance mode is active, but the teleport compatibility lock was unavailable.";
            }

            _mutex = mutex;
            _cookieLock = cookieLock;
            _ownsMutex = true;

            if (cookieLockAcquired)
            {
                message = "Multi-instance mode is ready.";
            }

            return true;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException or ObjectDisposedException or ArgumentException)
        {
            cookieLock?.Dispose();
            if (ownsMutex)
            {
                try
                {
                    mutex?.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                }
            }

            mutex?.Dispose();
            message = "Windows could not claim the Roblox instance lock.";
            return false;
        }
    }

    public void Disable()
    {
        _cookieLock?.Dispose();
        _cookieLock = null;

        if (_mutex is not null)
        {
            if (_ownsMutex)
            {
                try
                {
                    _mutex.ReleaseMutex();
                }
                catch (ApplicationException)
                {
                }
            }

            _mutex.Dispose();
            _mutex = null;
        }

        _ownsMutex = false;
    }

    public void Dispose()
    {
        Disable();
    }

    private static bool TryAcquire(Mutex mutex)
    {
        try
        {
            return mutex.WaitOne(0);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }
}
