using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.Services;
using Premisus.Infrastructure.Options;
using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Infrastructure.Storage;

internal interface IS3StorageAdapter
{
    Task PutObjectAsync(PutObjectRequest request, CancellationToken cancellationToken);
    Task<PhotoReadResult?> GetObjectAsync(string bucketName, string key, string fallbackContentType, CancellationToken cancellationToken);
    Task<string> GetPreSignedUrlAsync(GetPreSignedUrlRequest request);
    Task DeleteObjectAsync(DeleteObjectRequest request, CancellationToken cancellationToken);
}

internal sealed class AwsS3SdkAdapter : IS3StorageAdapter
{
    private readonly IAmazonS3 _s3Client;

    public AwsS3SdkAdapter(IAmazonS3 s3Client)
    {
        _s3Client = s3Client ?? throw new ArgumentNullException(nameof(s3Client));
    }

    public Task PutObjectAsync(PutObjectRequest request, CancellationToken cancellationToken) =>
        _s3Client.PutObjectAsync(request, cancellationToken);

    public async Task<PhotoReadResult?> GetObjectAsync(
        string bucketName,
        string key,
        string fallbackContentType,
        CancellationToken cancellationToken)
    {
        try
        {
            var response = await _s3Client.GetObjectAsync(
                new GetObjectRequest
                {
                    BucketName = bucketName,
                    Key = key
                },
                cancellationToken);

            var contentType = !string.IsNullOrWhiteSpace(response.Headers?.ContentType)
                ? response.Headers.ContentType
                : fallbackContentType;

            return new PhotoReadResult(new OwnedObjectStream(response.ResponseStream, response), contentType);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public Task<string> GetPreSignedUrlAsync(GetPreSignedUrlRequest request) =>
        _s3Client.GetPreSignedURLAsync(request);

    public Task DeleteObjectAsync(DeleteObjectRequest request, CancellationToken cancellationToken) =>
        _s3Client.DeleteObjectAsync(request, cancellationToken);

    private sealed class OwnedObjectStream : Stream
    {
        private readonly Stream _inner;
        private readonly IDisposable _owner;

        public OwnedObjectStream(Stream inner, IDisposable owner)
        {
            _inner = inner;
            _owner = owner;
        }

        public override bool CanRead => _inner.CanRead;
        public override bool CanSeek => _inner.CanSeek;
        public override bool CanWrite => _inner.CanWrite;
        public override long Length => _inner.Length;
        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override void Flush() => _inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            _inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);
        public override void SetLength(long value) => _inner.SetLength(value);
        public override void Write(byte[] buffer, int offset, int count) => _inner.Write(buffer, offset, count);

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _inner.Dispose();
                _owner.Dispose();
            }

            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            await _inner.DisposeAsync();
            _owner.Dispose();
            await base.DisposeAsync();
        }
    }
}

/// <summary>
/// AWS S3 and S3-compatible (DigitalOcean Spaces, MinIO, Cloudflare R2) private photo storage implementation.
/// </summary>
public sealed class S3PhotoStorageService : IPhotoStorageService
{
    private readonly IS3StorageAdapter _s3Adapter;
    private readonly S3StorageOptions _options;
    private readonly LegacyLocalPhotoFallback _legacyFallback;
    private readonly ILogger<S3PhotoStorageService>? _logger;
    private readonly int _expiryMinutes;
    private readonly Protocol _presignedProtocol;

    public S3PhotoStorageService(
        IOptions<S3StorageOptions> options,
        LegacyLocalPhotoFallback legacyFallback,
        ILogger<S3PhotoStorageService>? logger = null)
        : this(
            new AwsS3SdkAdapter(CreateClient(options?.Value ?? throw new ArgumentNullException(nameof(options)))),
            options,
            legacyFallback,
            logger)
    {
    }

    internal S3PhotoStorageService(
        IS3StorageAdapter s3Adapter,
        IOptions<S3StorageOptions> options,
        LegacyLocalPhotoFallback legacyFallback,
        ILogger<S3PhotoStorageService>? logger = null)
    {
        _s3Adapter = s3Adapter ?? throw new ArgumentNullException(nameof(s3Adapter));
        _options = options?.Value ?? throw new ArgumentNullException(nameof(options));
        _legacyFallback = legacyFallback ?? throw new ArgumentNullException(nameof(legacyFallback));
        _logger = logger;
        _expiryMinutes = PhotoStorageConfigurationValidator.NormalizeExpiryMinutes(
            _options.PresignedUrlExpiryMinutes,
            "S3Storage:PresignedUrlExpiryMinutes");
        _presignedProtocol = ResolvePresignedProtocol(_options.ServiceUrl);
    }

    internal static AmazonS3Config BuildAmazonS3Config(S3StorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var config = new AmazonS3Config
        {
            ForcePathStyle = options.ForcePathStyle
        };

        if (!string.IsNullOrWhiteSpace(options.ServiceUrl))
        {
            var serviceUri = new Uri(options.ServiceUrl.Trim(), UriKind.Absolute);
            config.ServiceURL = serviceUri.ToString().TrimEnd('/');
            // For S3-compatible endpoints such as DigitalOcean Spaces, set AuthenticationRegion
            // rather than RegionEndpoint so the SDK does not override ServiceURL with amazonaws.com.
            config.AuthenticationRegion = options.Region.Trim();
            config.UseHttp = string.Equals(serviceUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            config.RegionEndpoint = RegionEndpoint.GetBySystemName(options.Region.Trim());
        }

        return config;
    }

    internal static IAmazonS3 CreateClient(S3StorageOptions options)
    {
        var config = BuildAmazonS3Config(options);

        if (!string.IsNullOrWhiteSpace(options.AccessKey) &&
            !string.IsNullOrWhiteSpace(options.SecretKey))
        {
            var credentials = new BasicAWSCredentials(options.AccessKey.Trim(), options.SecretKey.Trim());
            return new AmazonS3Client(credentials, config);
        }

        // Uses AWS IAM Role / IRSA / EC2 instance profile credential chain when UseIamRole=true.
        return new AmazonS3Client(config);
    }

    private static Protocol ResolvePresignedProtocol(string? serviceUrl)
    {
        if (!string.IsNullOrWhiteSpace(serviceUrl) &&
            Uri.TryCreate(serviceUrl.Trim(), UriKind.Absolute, out var uri) &&
            uri.IsLoopback &&
            string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
        {
            return Protocol.HTTP;
        }

        return Protocol.HTTPS;
    }

    public async Task<PhotoUploadResult?> SaveAsync(PhotoUploadRequest? request, CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return null;
        }

        await using var validated = await PhotoUploadValidator.ValidateAndPrepareAsync(request, cancellationToken);

        var putRequest = new PutObjectRequest
        {
            BucketName = _options.BucketName.Trim(),
            Key = validated.ObjectKey,
            InputStream = validated.UploadStream,
            ContentType = validated.ContentType,
            AutoCloseStream = false
            // Never set PublicRead ACL — bucket and objects must remain strictly private.
        };

        await _s3Adapter.PutObjectAsync(putRequest, cancellationToken);

        _logger?.LogInformation(
            "Stored visitor photo in S3-compatible bucket for SocietyId {SocietyId} at key {ObjectKey} ({SizeBytes} bytes).",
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
        return await _s3Adapter.GetObjectAsync(_options.BucketName.Trim(), normalized, fallbackContentType, cancellationToken);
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

        var presignRequest = new GetPreSignedUrlRequest
        {
            BucketName = _options.BucketName.Trim(),
            Key = normalized,
            Verb = HttpVerb.GET,
            Protocol = _presignedProtocol,
            Expires = DateTime.UtcNow.AddMinutes(_expiryMinutes)
        };

        return await _s3Adapter.GetPreSignedUrlAsync(presignRequest);
    }

    public async Task DeleteAsync(string? storedKeyOrPath, CancellationToken cancellationToken = default)
    {
        var normalized = VisitorPhotoReference.TryNormalizePersistedReference(storedKeyOrPath);
        if (normalized is null || VisitorPhotoReference.IsLegacyLocalReference(normalized))
        {
            // Never automatically delete pre-existing local legacy photos from cloud provider cleanup paths.
            return;
        }

        await _s3Adapter.DeleteObjectAsync(
            new DeleteObjectRequest
            {
                BucketName = _options.BucketName.Trim(),
                Key = normalized
            },
            cancellationToken);
    }
}
