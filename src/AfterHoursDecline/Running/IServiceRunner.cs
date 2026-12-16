namespace AfterHoursDecline.Running;

public interface IServiceRunner
{
    Task<RunResult> RunPollAsync(CancellationToken ct);
}
