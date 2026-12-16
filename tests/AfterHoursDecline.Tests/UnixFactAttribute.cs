namespace AfterHoursDecline.Tests;

public sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "File modes apply only on Linux and macOS.";
        }
    }
}
