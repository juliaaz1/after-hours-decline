using AfterHoursDecline.Running;
using AfterHoursDecline.Tray;

namespace AfterHoursDecline;

public static class CommandLine
{
    // The message for the first argument after the command that the command doesn't take, or null when every argument is taken.
    public static string? UnknownArgument(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
        {
            return null;
        }
        var command = args[0];
        var flags = command switch
        {
            Constants.CommandRun => [BackgroundConstants.HiddenFlag, TrayConstants.NoTrayFlag],
            Constants.CommandSignIn => [Constants.DeviceCodeFlag],
            Constants.CommandSettings => [Constants.SelfTestFlag, BackgroundConstants.HiddenFlag],
            _ => Array.Empty<string>()
        };
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var unknown = args.Skip(1).FirstOrDefault(a => !flags.Contains(a, StringComparer.Ordinal) || !seen.Add(a));
        return unknown is null ? null : string.Format(Constants.UnknownArgumentFormat, unknown, command);
    }

    // The arguments for the run started by run --hidden: run, and --no-tray when args have it.
    public static string[] RelaunchArguments(IReadOnlyList<string> args) =>
        args.Contains(TrayConstants.NoTrayFlag, StringComparer.Ordinal)
            ? [Constants.CommandRun, TrayConstants.NoTrayFlag]
            : [Constants.CommandRun];
}
