using System.Text;
using AfterHoursDecline.Security;
using NodaTime;
using NodaTime.Text;

namespace AfterHoursDecline.Running;

public sealed class FirstRunMarker(string dataDir)
{
    private readonly string _path = Path.Combine(dataDir, Constants.FirstRunFileName);

    public Instant? Read()
    {
        if (!File.Exists(_path))
        {
            return null;
        }
        PrivateFiles.MakePrivate(_path);
        var result = InstantPattern.ExtendedIso.Parse(File.ReadAllText(_path).Trim());
        if (!result.Success)
        {
            throw new DeclineConfigurationException(
                $"The file {Constants.FirstRunFileName} in the data folder can't be read. "
                + "Delete it and the next run records a new first-run time.");
        }
        return result.Value;
    }

    public Instant GetOrCreate(Instant now)
    {
        if (Read() is { } existing)
        {
            return existing;
        }
        PrivateFiles.CreateDirectory(dataDir);
        var text = Encoding.UTF8.GetBytes(InstantPattern.ExtendedIso.Format(now));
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
