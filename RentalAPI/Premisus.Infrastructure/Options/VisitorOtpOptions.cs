namespace Premisus.Infrastructure.Options;

public sealed class VisitorOtpOptions
{
    public int MaxFailedAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
}
