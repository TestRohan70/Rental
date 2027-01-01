using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.Services;
using Premisus.Infrastructure.Options;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Infrastructure.Storage;

/// <summary>
/// Cross-platform local filesystem photo storage supporting Windows, Linux, VPS, and Docker volume mounts.
/// Stores files outside wwwroot using societies/{societyId}/visitors/{yyyy}/{MM}/{guid}.{ext} while
/// preserving read-only access to legacy /uploads/visitors/{fileName} references.
/// </summary>
public sealed class LocalPhotoStorageService : IPhotoStorageService
{
    private readonly PhotoStorageOptions _photoOptions;
    private readonly LocalStorageOptions _localOptions;
    private readonly IPhotoUrlSigner _photoUrlSigner;
    private readonly LegacyLocalPhotoFallback _legacyFallback;
    private readonly ILogger<LocalPhotoStorageService>? _logger;

    public LocalPhotoStorageService(
        IOptions<PhotoStorageOptions> photoOptions,
        IOptions<LocalStorageOptions> localOptions,
        IPhotoUrlSigner photoUrlSigner,
        LegacyLocalPhotoFallback legacyFallback,
        ILogger<LocalPhotoStorageService>? logger = null)
    {
        _photoOptions = photoOptions?.Value ?? new PhotoStorageOptions();
        _localOptions = localOptions?.Value ?? new LocalStorageOptions();
        _photoUrlSigner = photoUrlSigner ?? throw new ArgumentNullException(nameof(photoUrlSigner));
        _legacyFallback = legacyFallback ?? throw new ArgumentNullException(nameof(legacyFallback));
        _logger = logger;
    }

    public string ResolveStorageRoot()
    {
        if (!string.IsNullOrWhiteSpace(_localOptions.RootPath))
        {
            return Path.GetFullPath(_localOptions.RootPath.Trim());
        }

        return Path.GetFullPath(LegacyLocalPhotoFallback.GetDefaultPrivateUploadsRoot(_photoOptions.ContentRootPath));
    }

    public async Task<PhotoUploadResult?> SaveAsync(PhotoUploadRequest? request, CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return null;
        }

        await using var validated = await PhotoUploadValidator.ValidateAndPrepareAsync(request, cancellationToken);
        var root = ResolveStorageRoot();
        var segments = validated.ObjectKey.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var physicalPath = LegacyLocalPhotoFallback.ResolveSafePath(root, segments)
            ?? throw new InvalidOperationException("Invalid storage path for visitor photo.");

        var parentDirectory = Path.GetDirectoryName(physicalPath)
            ?? throw new InvalidOperationException("Unable to resolve directory for visitor photo.");
        Directory.CreateDirectory(parentDirectory);

        await using (var destination = new FileStream(physicalPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            await validated.UploadStream.CopyToAsync(destination, cancellationToken);
        }

        _logger?.LogInformation(
            "Stored visitor photo in Local storage for SocietyId {SocietyId} at key {ObjectKey} ({SizeBytes} bytes).",
            request.SocietyId,
            validated.ObjectKey,
            validated.SizeBytes);

        return new PhotoUploadResult(validated.ObjectKey, validated.ContentType, validated.SizeBytes);
    }

    public Task<PhotoReadResult?> OpenReadAsync(string storedKeyOrPath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var normalized = VisitorPhotoReference.TryNormalizePersistedReference(storedKeyOrPath);
        if (normalized is null)
        {
            return Task.FromResult<PhotoReadResult?>(null);
        }

        if (VisitorPhotoReference.IsLegacyLocalReference(normalized))
        {
            return Task.FromResult(_legacyFallback.OpenReadLegacy(normalized));
        }

        var root = ResolveStorageRoot();
        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var physicalPath = LegacyLocalPhotoFallback.ResolveSafePath(root, segments);
        if (physicalPath is null || !File.Exists(physicalPath))
        {
            return Task.FromResult<PhotoReadResult?>(null);
        }

        var extension = Path.GetExtension(physicalPath);
        if (!PhotoUploadValidator.IsAllowedExtension(extension))
        {
            return Task.FromResult<PhotoReadResult?>(null);
        }

        var stream = new FileStream(physicalPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
        return Task.FromResult<PhotoReadResult?>(
            new PhotoReadResult(stream, PhotoUploadValidator.GetContentType(extension)));
    }

    public Task<string?> GetReadUrlAsync(string? storedKeyOrPath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(_photoUrlSigner.SignPhotoPath(storedKeyOrPath));
    }

    public Task DeleteAsync(string? storedKeyOrPath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var normalized = VisitorPhotoReference.TryNormalizePersistedReference(storedKeyOrPath);
        if (normalized is null)
        {
            return Task.CompletedTask;
        }

        var root = ResolveStorageRoot();

        if (VisitorPhotoReference.IsLegacyLocalReference(normalized))
        {
            var legacyFileName = VisitorPhotoReference.TryExtractSafeLegacyFileName(normalized);
            if (legacyFileName is not null)
            {
                var appDataPath = LegacyLocalPhotoFallback.ResolveSafePath(
                    LegacyLocalPhotoFallback.GetDefaultPrivateUploadsRoot(_photoOptions.ContentRootPath),
                    legacyFileName);
                if (appDataPath is not null && File.Exists(appDataPath))
                {
                    File.Delete(appDataPath);
                }

                var customRootPath = LegacyLocalPhotoFallback.ResolveSafePath(root, legacyFileName);
                if (customRootPath is not null && File.Exists(customRootPath))
                {
                    File.Delete(customRootPath);
                }
            }

            return Task.CompletedTask;
        }

        var segments = normalized.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var physicalPath = LegacyLocalPhotoFallback.ResolveSafePath(root, segments);
        if (physicalPath is not null && File.Exists(physicalPath))
        {
            File.Delete(physicalPath);
        }

        return Task.CompletedTask;
    }
}
