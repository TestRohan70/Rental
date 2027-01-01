using Microsoft.Extensions.Options;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.Services;
using Premisus.Infrastructure.Options;
using System;
using System.IO;

namespace Premisus.Infrastructure.Storage;

/// <summary>
/// Read-only backward compatibility helper for legacy /uploads/visitors/{fileName} references
/// stored on local disk prior to provider-independent storage migration.
/// </summary>
public sealed class LegacyLocalPhotoFallback
{
    private readonly PhotoStorageOptions _photoOptions;
    private readonly LocalStorageOptions _localOptions;
    private readonly IPhotoUrlSigner _photoUrlSigner;

    public LegacyLocalPhotoFallback(
        IOptions<PhotoStorageOptions> photoOptions,
        IOptions<LocalStorageOptions> localOptions,
        IPhotoUrlSigner photoUrlSigner)
    {
        _photoOptions = photoOptions?.Value ?? new PhotoStorageOptions();
        _localOptions = localOptions?.Value ?? new LocalStorageOptions();
        _photoUrlSigner = photoUrlSigner;
    }

    public string? SignLegacyUrl(string? legacyReference)
    {
        if (!VisitorPhotoReference.IsLegacyLocalReference(legacyReference))
        {
            return null;
        }

        return _photoUrlSigner.SignPhotoPath(legacyReference);
    }

    public PhotoReadResult? OpenReadLegacy(string rawReference)
    {
        var safeFileName = VisitorPhotoReference.TryExtractSafeLegacyFileName(rawReference);
        if (safeFileName is null)
        {
            return null;
        }

        var extension = Path.GetExtension(safeFileName);
        if (!PhotoUploadValidator.IsAllowedExtension(extension))
        {
            return null;
        }

        var contentType = PhotoUploadValidator.GetContentType(extension);

        // 1. Explicit LocalStorage:RootPath (flat file or legacy /uploads/visitors subfolder)
        if (!string.IsNullOrWhiteSpace(_localOptions.RootPath))
        {
            var configuredFile = ResolveSafePath(_localOptions.RootPath, safeFileName);
            if (configuredFile is not null && File.Exists(configuredFile))
            {
                return new PhotoReadResult(File.OpenRead(configuredFile), contentType);
            }

            var configuredLegacySubdir = Path.Combine(_localOptions.RootPath, "uploads", "visitors");
            var configuredLegacyFile = ResolveSafePath(configuredLegacySubdir, safeFileName);
            if (configuredLegacyFile is not null && File.Exists(configuredLegacyFile))
            {
                return new PhotoReadResult(File.OpenRead(configuredLegacyFile), contentType);
            }
        }

        // 2. Default private App_Data/uploads/visitors location
        var appDataRoot = GetDefaultPrivateUploadsRoot(_photoOptions.ContentRootPath);
        var appDataFile = ResolveSafePath(appDataRoot, safeFileName);
        if (appDataFile is not null && File.Exists(appDataFile))
        {
            return new PhotoReadResult(File.OpenRead(appDataFile), contentType);
        }

        // 3. Historical pre-Phase-2 wwwroot/uploads/visitors read-only fallback
        if (!string.IsNullOrWhiteSpace(_photoOptions.WebRootPath))
        {
            var legacyWebRoot = Path.Combine(_photoOptions.WebRootPath, "uploads", "visitors");
            var webRootFile = ResolveSafePath(legacyWebRoot, safeFileName);
            if (webRootFile is not null && File.Exists(webRootFile))
            {
                return new PhotoReadResult(File.OpenRead(webRootFile), contentType);
            }
        }

        return null;
    }

    internal static string GetDefaultPrivateUploadsRoot(string? contentRootPath)
    {
        var contentRoot = string.IsNullOrWhiteSpace(contentRootPath)
            ? AppContext.BaseDirectory
            : contentRootPath;
        return Path.Combine(contentRoot, "App_Data", "uploads", "visitors");
    }

    internal static string? ResolveSafePath(string rootDir, params string[] relativeSegments)
    {
        if (string.IsNullOrWhiteSpace(rootDir) || relativeSegments.Length == 0)
        {
            return null;
        }

        var fullRoot = Path.GetFullPath(rootDir.Trim())
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var combinedSegments = new string[relativeSegments.Length + 1];
        combinedSegments[0] = fullRoot;
        Array.Copy(relativeSegments, 0, combinedSegments, 1, relativeSegments.Length);

        var combined = Path.GetFullPath(Path.Combine(combinedSegments));
        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        return combined.StartsWith(fullRoot + Path.DirectorySeparatorChar, comparison)
            ? combined
            : null;
    }
}
