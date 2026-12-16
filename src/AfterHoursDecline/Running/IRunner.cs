namespace AfterHoursDecline.Running;

public interface IRunner : IServiceRunner
{
    Task<RunResult> RunOnceAsync(bool dryRun, CancellationToken ct);
}
