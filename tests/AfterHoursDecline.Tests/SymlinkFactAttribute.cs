namespace AfterHoursDecline.Tests;

// Skips the test when this account can't create a symbolic link.
public sealed class SymlinkFactAttribute : FactAttribute
{
    public SymlinkFactAttribute()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ahd-symlink-probe-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var target = Path.Combine(dir, "target");
            File.WriteAllText(target, string.Empty);
            File.CreateSymbolicLink(Path.Combine(dir, "link"), target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Skip = "This account can't create symbolic links.";
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
