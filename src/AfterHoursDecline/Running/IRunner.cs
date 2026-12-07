namespace AfterHoursDecline.Running;

public interface IRunner
{
    Task<RunResult> RunOnceAsync(bool dryRun, CancellationToken ct);

    Task RunAsync(CancellationToken ct);
}
