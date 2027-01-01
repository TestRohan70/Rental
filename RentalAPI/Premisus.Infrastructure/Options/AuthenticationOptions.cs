namespace Premisus.Infrastructure.Options;

public sealed class AuthenticationOptions
{
    public bool AllowLegacyPlaintextPasswordUpgrade { get; set; } = true;
}
