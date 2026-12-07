namespace Premisus.Application.Common.Interfaces;

public interface IPasswordHasherService
{
    string HashPassword(string password);
    string HashIdentityPassword(string password);
    bool VerifyPassword(string hashedPassword, string providedPassword);
    bool VerifyStrictHash(string hashedPassword, string providedPassword);
    bool RequiresBcryptUpgrade(string? storedPassword);
}
