using Microsoft.AspNetCore.Identity;
using Premisus.Application.Common.Interfaces;
using System;

namespace Premisus.Infrastructure.Identity;

public sealed class PasswordHasherService : IPasswordHasherService
{
    private readonly PasswordHasher<object> _identityHasher = new();

    public string HashPassword(string password)
    {
        return BCrypt.Net.BCrypt.HashPassword(password);
    }

    public string HashIdentityPassword(string password)
    {
        return _identityHasher.HashPassword(new object(), password);
    }

    public bool VerifyPassword(string hashedPassword, string providedPassword)
    {
        if (string.IsNullOrWhiteSpace(hashedPassword) || string.IsNullOrEmpty(providedPassword))
        {
            return false;
        }

        if (hashedPassword.StartsWith("$2", StringComparison.Ordinal))
        {
            try
            {
                return BCrypt.Net.BCrypt.Verify(providedPassword, hashedPassword);
            }
            catch
            {
                return false;
            }
        }

        if (hashedPassword.StartsWith("AQAAAA", StringComparison.Ordinal))
        {
            try
            {
                var result = _identityHasher.VerifyHashedPassword(new object(), hashedPassword, providedPassword);
                return result != PasswordVerificationResult.Failed;
            }
            catch
            {
                return false;
            }
        }

        // Preserve legacy unhashed comparison compatibility until Phase 4 migration
        return string.Equals(hashedPassword, providedPassword, StringComparison.Ordinal);
    }

    public bool VerifyStrictHash(string hashedPassword, string providedPassword)
    {
        if (string.IsNullOrWhiteSpace(hashedPassword) || string.IsNullOrEmpty(providedPassword))
        {
            return false;
        }

        if (hashedPassword.StartsWith("$2", StringComparison.Ordinal))
        {
            try
            {
                return BCrypt.Net.BCrypt.Verify(providedPassword, hashedPassword);
            }
            catch
            {
                return false;
            }
        }

        if (hashedPassword.StartsWith("AQAAAA", StringComparison.Ordinal))
        {
            try
            {
                var result = _identityHasher.VerifyHashedPassword(new object(), hashedPassword, providedPassword);
                return result != PasswordVerificationResult.Failed;
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    public bool RequiresBcryptUpgrade(string? storedPassword)
    {
        return !string.IsNullOrWhiteSpace(storedPassword) &&
               !storedPassword.StartsWith("$2", StringComparison.Ordinal) &&
               !storedPassword.StartsWith("AQAAAA", StringComparison.Ordinal);
    }
}
