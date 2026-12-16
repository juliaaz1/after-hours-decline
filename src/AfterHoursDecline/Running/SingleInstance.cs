using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using AfterHoursDecline.Security;

namespace AfterHoursDecline.Running;

public interface IInstanceState
{
    bool IsHeld(string dataDir);
    int? HolderProcessId(string dataDir);
}

public sealed class SystemInstanceState : IInstanceState
{
    public bool IsHeld(string dataDir) => SingleInstance.IsHeld(dataDir);

    public int? HolderProcessId(string dataDir) => SingleInstance.HolderProcessId(dataDir);
}

public static class SingleInstance
{
    // With recordHolder false, takes the locks without writing run.pid, and deletes a run.pid left by a run that ended without
    // removing it. Null when another copy holds either lock.
    // On Windows the locks are the run.lock file lock, which holds across sessions, and a mutex of the current session.
    public static IDisposable? TryAcquire(string dataDir, bool recordHolder = true)
    {
        var fullDir = Path.GetFullPath(dataDir);
        PrivateFiles.CreateDirectory(fullDir);
        var pidPath = Path.Combine(fullDir, BackgroundConstants.PidFileName);
        var handle = Acquire(MutexName(fullDir), Path.Combine(fullDir, Constants.RunLockFileName), recordHolder ? pidPath : null);
        if (handle is not null && !recordHolder)
        {
            DeleteStalePid(pidPath);
        }
        return handle;
    }

    // Holds the settings window lock for settingsFile, or returns null when another process holds it. The lock is a mutex of
    // the current session on Windows and a lock file elsewhere.
    internal static IDisposable? TryHoldSettingsWindow(string settingsFile)
    {
        var key = SettingsKey(settingsFile);
        return Acquire(
            BackgroundConstants.SettingsMutexNamePrefix + key,
            OperatingSystem.IsWindows() ? null : SettingsWindowLockFile(settingsFile),
            SettingsWindowFile(key, BackgroundConstants.SettingsPidExtension));
    }

    // The lock file of the settings window for settingsFile. Only systems other than Windows use it.
    internal static string SettingsWindowLockFile(string settingsFile) =>
        SettingsWindowFile(SettingsKey(settingsFile), BackgroundConstants.SettingsLockExtension);

    // The process ID recorded by the holder of the settings window lock for settingsFile, or null when none is recorded.
    internal static int? SettingsWindowHolder(string settingsFile) =>
        ReadProcessId(SettingsWindowFile(SettingsKey(settingsFile), BackgroundConstants.SettingsPidExtension));

    // Takes the named mutex on Windows and the file lock on lockPath when one is given, and writes this process ID to pidPath
    // when one is given. Returns null when another process holds either lock, or when lockPath exists in a folder this user
    // can write and still can't be opened, as while another process checks whether it is held.
    internal static IDisposable? Acquire(string mutexName, string? lockPath, string? pidPath) =>
        Acquire(mutexName, lockPath, pidPath, path => PrivateFiles.Open(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));

    // openLock opens the lock file with no sharing.
    internal static IDisposable? Acquire(string mutexName, string? lockPath, string? pidPath, Func<string, FileStream> openLock)
    {
        Mutex? mutex = null;
        if (OperatingSystem.IsWindows())
        {
            mutex = new Mutex(true, mutexName, out var created);
            if (!created)
            {
                mutex.Dispose();
                return null;
            }
        }
        FileStream? file;
        try
        {
            file = lockPath is null ? null : openLock(lockPath);
        }
        catch (IOException) when (lockPath is not null && (IsFileLocked(lockPath) || IsBusyLockFile(lockPath)))
        {
            mutex?.Dispose();
            return null;
        }
        catch (Exception)
        {
            mutex?.Dispose();
            throw;
        }
        var lockHandle = new Locks(file, mutex);
        if (pidPath is null)
        {
            return lockHandle;
        }
        try
        {
            PrivateFiles.WriteAtomically(
                pidPath, stream => stream.Write(Encoding.ASCII.GetBytes(Environment.ProcessId.ToString(CultureInfo.InvariantCulture))));
        }
        catch (Exception)
        {
            lockHandle.Dispose();
            throw;
        }
        return new Holder(lockHandle, pidPath);
    }

    public static bool IsHeld(string dataDir)
    {
        var fullDir = Path.GetFullPath(dataDir);
        if (OperatingSystem.IsWindows() && Mutex.TryOpenExisting(MutexName(fullDir), out var existing))
        {
            existing.Dispose();
            return true;
        }
        return IsFileLocked(Path.Combine(fullDir, Constants.RunLockFileName));
    }

    public static int? HolderProcessId(string dataDir) =>
        ReadProcessId(Path.Combine(Path.GetFullPath(dataDir), BackgroundConstants.PidFileName));

    // The first characters of the SHA-256 hash of the full path, upper-cased except on Linux.
    internal static string SettingsKey(string settingsFile)
    {
        var fullPath = Path.GetFullPath(settingsFile);
        var normalized = OperatingSystem.IsLinux() ? fullPath : fullPath.ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..BackgroundConstants.MutexHashChars];
    }

    private static string SettingsWindowFile(string key, string extension) =>
        Path.Combine(Path.GetTempPath(), BackgroundConstants.SettingsFilePrefix + key + extension);

    private static int? ReadProcessId(string pidPath)
    {
        try
        {
            var text = File.ReadAllText(pidPath);
            return int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static string MutexName(string dataDir)
    {
        var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dataDir)).ToUpperInvariant();
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..BackgroundConstants.MutexHashChars];
        return BackgroundConstants.MutexNamePrefix + hash;
    }

    // True when the file at lockPath exists and another handle holds it.
    private static bool IsFileLocked(string lockPath)
    {
        if (!File.Exists(lockPath))
        {
            return false;
        }
        try
        {
            using var probe = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
    }

    // True when the file at lockPath exists and this user can write to its folder.
    private static bool IsBusyLockFile(string lockPath) =>
        File.Exists(lockPath) && Path.GetDirectoryName(lockPath) is { Length: > 0 } folder && PrivateFiles.CanWrite(folder);

    private static void DeleteStalePid(string pidPath)
    {
        try
        {
            File.Delete(pidPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed class Locks(FileStream? file, Mutex? mutex) : IDisposable
    {
        public void Dispose()
        {
            file?.Dispose();
            mutex?.Dispose();
        }
    }

    private sealed class Holder(IDisposable lockHandle, string pidPath) : IDisposable
    {
        public void Dispose()
        {
            try
            {
                File.Delete(pidPath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
            lockHandle.Dispose();
        }
    }
}
