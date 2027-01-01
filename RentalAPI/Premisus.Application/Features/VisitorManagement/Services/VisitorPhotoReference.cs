using System;
using System.IO;
using System.Text.RegularExpressions;

namespace Premisus.Application.Features.VisitorManagement.Services;

/// <summary>
/// Normalizes and validates provider-neutral photo keys and legacy local visitor photo references.
/// </summary>
public static partial class VisitorPhotoReference
{
    public const string LegacyPrefix = "/uploads/visitors/";

    [GeneratedRegex(@"^societies/[1-9][0-9]*/visitors/[0-9]{4}/(0[1-9]|1[0-2])/[0-9a-f]{32}\.(jpg|jpeg|png|webp)$", RegexOptions.Compiled)]
    private static partial Regex ProviderKeyRegex();

    [GeneratedRegex(@"^[A-Za-z0-9_-]+\.(jpg|jpeg|png|webp)$", RegexOptions.Compiled)]
    private static partial Regex SafeLegacyFileNameRegex();

    public static bool IsLegacyLocalReference(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return false;
        }

        var trimmed = reference.Split('?')[0].Trim();
        return trimmed.StartsWith(LegacyPrefix, StringComparison.OrdinalIgnoreCase) ||
               (!trimmed.Contains('/') && !trimmed.Contains('\\') && SafeLegacyFileNameRegex().IsMatch(trimmed));
    }

    public static string BuildObjectKey(int societyId, DateTimeOffset utcNow, Guid objectId, string normalizedExtension)
    {
        if (societyId <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(societyId), "SocietyId must be positive.");
        }

        var ext = normalizedExtension.Trim().ToLowerInvariant();
        if (!ext.StartsWith('.'))
        {
            ext = "." + ext;
        }

        if (ext is not (".jpg" or ".jpeg" or ".png" or ".webp"))
        {
            throw new InvalidOperationException("Unsupported image extension.");
        }

        var utc = utcNow.ToUniversalTime();
        return $"societies/{societyId}/visitors/{utc:yyyy}/{utc:MM}/{objectId:N}{ext}";
    }

    public static string? TryNormalizePersistedReference(string? rawInput)
    {
        if (string.IsNullOrWhiteSpace(rawInput))
        {
            return null;
        }

        var candidate = rawInput.Split('?')[0].Trim();
        if (candidate.Contains('\\') ||
            candidate.Contains("..", StringComparison.Ordinal) ||
            candidate.Contains('%', StringComparison.Ordinal) ||
            candidate.IndexOf('\0') >= 0)
        {
            return null;
        }

        const string apiPhotosPrefix = "/api/Visitor/photos/";
        if (candidate.StartsWith(apiPhotosPrefix, StringComparison.OrdinalIgnoreCase))
        {
            candidate = candidate[apiPhotosPrefix.Length..];
        }

        // Canonical new provider-neutral key: societies/{societyId}/visitors/{yyyy}/{MM}/{guid}.{ext}
        var trimmedLeadingSlash = candidate.TrimStart('/');
        if (ProviderKeyRegex().IsMatch(trimmedLeadingSlash))
        {
            return trimmedLeadingSlash;
        }

        // Legacy flat reference: /uploads/visitors/{fileName} or {fileName}
        if (candidate.StartsWith(LegacyPrefix, StringComparison.OrdinalIgnoreCase))
        {
            var fileName = candidate[LegacyPrefix.Length..];
            if (SafeLegacyFileNameRegex().IsMatch(fileName))
            {
                return $"{LegacyPrefix}{fileName}";
            }

            return null;
        }

        if (!candidate.Contains('/') && SafeLegacyFileNameRegex().IsMatch(candidate))
        {
            return $"{LegacyPrefix}{candidate}";
        }

        return null;
    }

    public static string? TryExtractSafeLegacyFileName(string? rawInput)
    {
        var normalized = TryNormalizePersistedReference(rawInput);
        if (normalized is null || !normalized.StartsWith(LegacyPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return Path.GetFileName(normalized);
    }
}
