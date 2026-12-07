namespace AfterHoursDecline.Running;

public interface IRunner
{
    Task<int> RunOnceAsync(bool dryRun, CancellationToken ct);

    Task RunAsync(CancellationToken ct);
}
