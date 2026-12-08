using System.Text;
using AfterHoursDecline.Security;
using NodaTime;
using NodaTime.Text;

namespace AfterHoursDecline.Running;

public sealed record FirstRun(Instant Time, string? AccountId);

public sealed class FirstRunMarker(string dataDir)
{
    private readonly string _path = Path.Combine(dataDir, Constants.FirstRunFileName);

    public FirstRun? Read()
    {
        if (!File.Exists(_path))
        {
            return null;
        }
        PrivateFiles.MakePrivate(_path);
        var parts = File.ReadAllText(_path).Trim().Split(Constants.FirstRunSeparator, StringSplitOptions.RemoveEmptyEntries);
        var result = parts.Length is 1 or 2 ? InstantPattern.ExtendedIso.Parse(parts[0]) : null;
        if (result is not { Success: true })
        {
            throw new DeclineConfigurationException(
                $"The file {Constants.FirstRunFileName} in the data folder can't be read. "
                + "Delete it and the next run records a new first-run time.");
        }
        return new FirstRun(result.Value, parts.Length == 2 ? parts[1] : null);
    }

    public Instant GetOrCreate(Instant now, string accountId)
    {
        if (Read() is { } existing && existing.AccountId == accountId)
        {
            return existing.Time;
        }
        Delete();
        PrivateFiles.CreateDirectory(dataDir);
        var text = Encoding.UTF8.GetBytes(InstantPattern.ExtendedIso.Format(now) + Constants.FirstRunSeparator + accountId);
        PrivateFiles.WriteThenMove(_path, text, temp => File.Move(temp, _path, overwrite: false));
        return now;
    }

    public bool Delete()
    {
        if (!File.Exists(_path))
        {
            return false;
        }
        File.Delete(_path);
        return true;
    }
}
