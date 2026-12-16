namespace AfterHoursDecline;

// Why a saved sign-in could not be used.
public enum SignInFailure
{
    Missing,
    Expired,
    Mismatch
}

public sealed class DeclineConfigurationException : Exception
{
    public DeclineConfigurationException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }

    public DeclineConfigurationException(string message, SignInFailure signIn, Exception? inner = null)
        : base(message, inner)
    {
        SignIn = signIn;
    }

    // Set when the error is a saved sign-in that could not be used.
    public SignInFailure? SignIn { get; }
}
