namespace AfterHoursDecline.Running;

public sealed record RunResult(int Declined, int Tentative, int Failed, bool Skipped);
