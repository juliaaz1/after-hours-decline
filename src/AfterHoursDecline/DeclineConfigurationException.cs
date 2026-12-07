namespace AfterHoursDecline;

public sealed class DeclineConfigurationException(string message, Exception? inner = null) : Exception(message, inner);
