using AfterHoursDecline.Hours;
using NodaTime;

namespace AfterHoursDecline.Running;

public sealed record MailboxHours(WorkingHours Hours, Instant? ServerTime);
