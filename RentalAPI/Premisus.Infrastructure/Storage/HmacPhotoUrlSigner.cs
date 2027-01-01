using Microsoft.Extensions.Options;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.Services;
using Premisus.Infrastructure.Options;
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace Premisus.Infrastructure.Storage;

public sealed class HmacPhotoUrlSigner : IPhotoUrlSigner
{
    private readonly byte[] _signingKey;
    private readonly TimeSpan _defaultLifetime;

    public HmacPhotoUrlSigner(IOptions<PhotoStorageOptions> photoStorageOptions)
    {
        var options = photoStorageOptions?.Value
            ?? throw new ArgumentNullException(nameof(photoStorageOptions));

        if (string.IsNullOrWhiteSpace(options.SigningKey) ||
            Encoding.UTF8.GetByteCount(options.SigningKey) < 32)
        {
            throw new InvalidOperationException(
                "PhotoStorage:SigningKey must be configured as a dedicated secret at least 32 bytes long before initializing photo URL signing.");
        }

        var expiryMinutes = PhotoStorageConfigurationValidator.NormalizeExpiryMinutes(
            options.PresignedUrlExpiryMinutes,
            "PhotoStorage:PresignedUrlExpiryMinutes");

        _defaultLifetime = TimeSpan.FromMinutes(expiryMinutes);
        _signingKey = SHA256.HashData(Encoding.UTF8.GetBytes($"premisus-photo-hmac-v1:{options.SigningKey}"));
    }

    public string? SignPhotoPath(string? storedPath)
    {
        var routeSegment = ResolveCanonicalRoutePath(storedPath);
        if (routeSegment is null)
        {
            return null;
        }

        var expires = DateTimeOffset.UtcNow.Add(_defaultLifetime).ToUnixTimeSeconds();
        var signature = ComputeSignature(routeSegment, expires);
        var escapedPath = string.Join(
            '/',
            routeSegment.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Uri.EscapeDataString));

        return $"/api/Visitor/photos/{escapedPath}?exp={expires}&sig={signature}";
    }

    public bool ValidateSignedRequest(string photoPathOrFileName, long expiresUnix, string signature)
    {
        if (string.IsNullOrWhiteSpace(photoPathOrFileName) || string.IsNullOrWhiteSpace(signature))
        {
            return false;
        }

        var canonicalRoutePath = ResolveCanonicalRoutePath(photoPathOrFileName);
        if (canonicalRoutePath is null)
        {
            return false;
        }

        if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() > expiresUnix)
        {
            return false;
        }

        var expected = ComputeSignature(canonicalRoutePath, expiresUnix);
        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var actualBytes = Encoding.UTF8.GetBytes(signature.Trim());

        return expectedBytes.Length == actualBytes.Length &&
               CryptographicOperations.FixedTimeEquals(expectedBytes, actualBytes);
    }

    private static string? ResolveCanonicalRoutePath(string? rawInput)
    {
        var normalized = VisitorPhotoReference.TryNormalizePersistedReference(rawInput);
        if (normalized is null)
        {
            return null;
        }

        if (normalized.StartsWith(VisitorPhotoReference.LegacyPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetFileName(normalized);
        }

        return normalized;
    }

    private string ComputeSignature(string canonicalRoutePath, long expiresUnix)
    {
        var payload = Encoding.UTF8.GetBytes($"{canonicalRoutePath}:{expiresUnix}");
        var mac = HMACSHA256.HashData(_signingKey, payload);
        return Convert.ToHexString(mac).ToLowerInvariant();
    }
}
