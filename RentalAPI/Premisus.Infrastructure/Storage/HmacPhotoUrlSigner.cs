using Premisus.Application.Common.Interfaces;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.Authentication.DTOs;
using Premisus.Application.Features.Authentication.Interfaces;
using Premisus.Application.Features.NotificationManagement.DTOs;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Application.Features.SecurityManagement.DTOs;
using Premisus.Application.Features.SecurityManagement.Interfaces;
using Premisus.Application.Features.SocietyConfiguration.DTOs;
using Premisus.Application.Features.SocietyConfiguration.Interfaces;
using Premisus.Application.Features.SocietyManagement.DTOs;
using Premisus.Application.Features.SocietyManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Microsoft.Extensions.Options;
using Premisus.Infrastructure.Options;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Premisus.Infrastructure.Storage;

public sealed class HmacPhotoUrlSigner : IPhotoUrlSigner
{
    private readonly byte[] _signingKey;
    private static readonly TimeSpan DefaultLifetime = TimeSpan.FromHours(1);

    public HmacPhotoUrlSigner(IOptions<JwtSettings> jwtOptions)
    {
        var key = jwtOptions.Value.Key;
        if (string.IsNullOrWhiteSpace(key))
        {
            throw new InvalidOperationException("JWT signing key must be configured before initializing photo URL signing.");
        }

        // Derive a dedicated subkey so the primary JWT key is never directly reused
        _signingKey = SHA256.HashData(Encoding.UTF8.GetBytes($"premisus-photo-signing:{key}"));
    }

    public string? SignPhotoPath(string? storedPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return null;
        }

        var fileName = Path.GetFileName(storedPath.Split('?')[0]);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var expires = DateTimeOffset.UtcNow.Add(DefaultLifetime).ToUnixTimeSeconds();
        var signature = ComputeSignature(fileName, expires);

        return $"/api/Visitor/photos/{Uri.EscapeDataString(fileName)}?exp={expires}&sig={signature}";
    }

    public bool ValidateSignedRequest(string fileName, long expiresUnix, string signature)
    {
        if (string.IsNullOrWhiteSpace(fileName) || string.IsNullOrWhiteSpace(signature))
        {
            return false;
        }

        var safeFileName = Path.GetFileName(fileName);
        if (!string.Equals(safeFileName, fileName, StringComparison.Ordinal))
        {
            return false;
        }

        if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > expiresUnix)
        {
            return false;
        }

        var expected = ComputeSignature(safeFileName, expiresUnix);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var actualBytes = Encoding.UTF8.GetBytes(signature.Trim());

        return expectedBytes.Length == actualBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }

    private string ComputeSignature(string fileName, long expiresUnix)
    {
        var payload = Encoding.UTF8.GetBytes($"{fileName}:{expiresUnix}");
        var mac = HMACSHA256.HashData(_signingKey, payload);
        return Convert.ToHexString(mac).ToLowerInvariant();
    }
}
