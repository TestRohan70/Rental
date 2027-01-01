using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;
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

internal interface IAzureBlobContainerAdapter
{
    Task UploadAsync(string blobKey, Stream content, string contentType, CancellationToken cancellationToken);
    Task<PhotoReadResult?> OpenReadAsync(string blobKey, string fallbackContentType, CancellationToken cancellationToken);
    Task<string> GenerateReadOnlySasUrlAsync(string blobKey, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken);
    Task DeleteIfExistsAsync(string blobKey, CancellationToken cancellationToken);
}

internal sealed class AzureBlobSdkContainerAdapter : IAzureBlobContainerAdapter
{
    private readonly BlobServiceClient _serviceClient;
    private readonly BlobContainerClient _containerClient;
    private readonly string _containerName;

    public AzureBlobSdkContainerAdapter(AzureStorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _containerName = options.ContainerName.Trim();
        _serviceClient = CreateServiceClient(options);
        _containerClient = _serviceClient.GetBlobContainerClient(_containerName);
    }

    internal static BlobServiceClient CreateServiceClient(AzureStorageOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            return new BlobServiceClient(options.ConnectionString.Trim());
        }

        if (options.UseManagedIdentity && !string.IsNullOrWhiteSpace(options.ServiceUri))
        {
            return new BlobServiceClient(new Uri(options.ServiceUri.Trim(), UriKind.Absolute), new DefaultAzureCredential());
        }

        throw new InvalidOperationException(
            "AzureStorage requires either AzureStorage:ConnectionString or AzureStorage:ServiceUri with AzureStorage:UseManagedIdentity=true.");
    }

    public async Task UploadAsync(string blobKey, Stream content, string contentType, CancellationToken cancellationToken)
    {
        var blobClient = _containerClient.GetBlobClient(blobKey);
        var uploadOptions = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = contentType }
        };

        await blobClient.UploadAsync(content, uploadOptions, cancellationToken);
    }

    public async Task<PhotoReadResult?> OpenReadAsync(
        string blobKey,
        string fallbackContentType,
        CancellationToken cancellationToken)
    {
        var blobClient = _containerClient.GetBlobClient(blobKey);
        try
        {
            var streaming = await blobClient.DownloadStreamingAsync(cancellationToken: cancellationToken);
            var contentType = !string.IsNullOrWhiteSpace(streaming.Value.Details?.ContentType)
                ? streaming.Value.Details.ContentType
                : fallbackContentType;

            return new PhotoReadResult(streaming.Value.Content, contentType);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }

    public async Task<string> GenerateReadOnlySasUrlAsync(
        string blobKey,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken)
    {
        var blobClient = _containerClient.GetBlobClient(blobKey);
        var startsAtUtc = DateTimeOffset.UtcNow.AddMinutes(-5);

        if (blobClient.CanGenerateSasUri)
        {
            var sasBuilder = new BlobSasBuilder
            {
                BlobContainerName = _containerName,
                BlobName = blobKey,
                Resource = "b",
                StartsOn = startsAtUtc,
                ExpiresOn = expiresAtUtc
            };
            sasBuilder.SetPermissions(BlobSasPermissions.Read);
            return blobClient.GenerateSasUri(sasBuilder).ToString();
        }

        var delegationKey = await _serviceClient.GetUserDelegationKeyAsync(
            startsOn: startsAtUtc,
            expiresOn: expiresAtUtc,
            cancellationToken: cancellationToken);

        var userDelegationSas = new BlobSasBuilder
        {
            BlobContainerName = _containerName,
            BlobName = blobKey,
            Resource = "b",
            StartsOn = startsAtUtc,
            ExpiresOn = expiresAtUtc
        };
        userDelegationSas.SetPermissions(BlobSasPermissions.Read);

        var uriBuilder = new BlobUriBuilder(blobClient.Uri)
        {
            Sas = userDelegationSas.ToSasQueryParameters(delegationKey.Value, _serviceClient.AccountName)
        };

        return uriBuilder.ToUri().ToString();
    }

    public async Task DeleteIfExistsAsync(string blobKey, CancellationToken cancellationToken)
    {
        var blobClient = _containerClient.GetBlobClient(blobKey);
        await blobClient.DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);
    }
}

/// <summary>
/// Private Azure Blob Storage provider supporting connection-string SharedKey SAS and
/// Azure Managed Identity (DefaultAzureCredential + User Delegation SAS) with legacy local fallback.
/// </summary>
public sealed class AzureBlobPhotoStorageService : IPhotoStorageService
{
    private readonly IAzureBlobContainerAdapter _containerAdapter;
    private readonly AzureStorageOptions _options;
    private readonly LegacyLocalPhotoFallback _legacyFallback;
    private readonly ILogger<AzureBlobPhotoStorageService>? _logger;
    private readonly int _expiryMinutes;

    public AzureBlobPhotoStorageService(
        IOptions<AzureStorageOptions> options,
        LegacyLocalPhotoFallback legacyFallback,
        ILogger<AzureBlobPhotoStorageService>? logger = null)
        : this(
            new AzureBlobSdkContainerAdapter(options?.Value ?? throw new ArgumentNullException(nameof(options))),
            options,
            legacyFallback,
            logger)
    {
    }

    internal AzureBlobPhotoStorageService(
        IAzureBlobContainerAdapter containerAdapter,
        IOptions<AzureStorageOptions> options,
        LegacyLocalPhotoFallback legacyFallback,
        ILogger<AzureBlobPhotoStorageService>? logger = null)
    {
        _containerAdapter = containerAdapter ?? throw new ArgumentNullException(nameof(containerAdapter));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _legacyFallback = legacyFallback ?? throw new ArgumentNullException(nameof(legacyFallback));
        _logger = logger;
        _expiryMinutes = PhotoStorageConfigurationValidator.NormalizeExpiryMinutes(
            _options.PresignedUrlExpiryMinutes,
            "AzureStorage:PresignedUrlExpiryMinutes");
    }

    public async Task<PhotoUploadResult?> SaveAsync(PhotoUploadRequest? request, CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return null;
        }

        await using var validated = await PhotoUploadValidator.ValidateAndPrepareAsync(request, cancellationToken);
        await _containerAdapter.UploadAsync(validated.ObjectKey, validated.UploadStream, validated.ContentType, cancellationToken);

        _logger?.LogInformation(
            "Stored visitor photo in private Azure Blob container {ContainerName} for SocietyId {SocietyId} at key {ObjectKey} ({SizeBytes} bytes).",
            _options.ContainerName.Trim(),
            request.SocietyId,
            validated.ObjectKey,
            validated.SizeBytes);

        return new PhotoUploadResult(validated.ObjectKey, validated.ContentType, validated.SizeBytes);
    }

    public async Task<PhotoReadResult?> OpenReadAsync(string storedKeyOrPath, CancellationToken cancellationToken = default)
    {
        var normalized = VisitorPhotoReference.TryNormalizePersistedReference(storedKeyOrPath);
        if (normalized is null)
        {
            return null;
        }

        if (VisitorPhotoReference.IsLegacyLocalReference(normalized))
        {
            return _legacyFallback.OpenReadLegacy(normalized);
        }

        var fallbackContentType = PhotoUploadValidator.GetContentType(Path.GetExtension(normalized));
        return await _containerAdapter.OpenReadAsync(normalized, fallbackContentType, cancellationToken);
    }

    public async Task<string?> GetReadUrlAsync(string? storedKeyOrPath, CancellationToken cancellationToken = default)
    {
        var normalized = VisitorPhotoReference.TryNormalizePersistedReference(storedKeyOrPath);
        if (normalized is null)
        {
            return null;
        }

        if (VisitorPhotoReference.IsLegacyLocalReference(normalized))
        {
            return _legacyFallback.SignLegacyUrl(normalized);
        }

        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(_expiryMinutes);
        return await _containerAdapter.GenerateReadOnlySasUrlAsync(normalized, expiresAt, cancellationToken);
    }

    public async Task DeleteAsync(string? storedKeyOrPath, CancellationToken cancellationToken = default)
    {
        var normalized = VisitorPhotoReference.TryNormalizePersistedReference(storedKeyOrPath);
        if (normalized is null || VisitorPhotoReference.IsLegacyLocalReference(normalized))
        {
            // Never automatically delete pre-existing local legacy photos from cloud cleanup paths.
            return;
        }

        await _containerAdapter.DeleteIfExistsAsync(normalized, cancellationToken);
    }
}
