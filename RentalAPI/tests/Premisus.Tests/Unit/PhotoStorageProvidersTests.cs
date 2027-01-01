using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.Services;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Premisus.Infrastructure;
using Premisus.Infrastructure.Options;
using Premisus.Infrastructure.Storage;
using RentalAPI.Extensions;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xunit;

namespace Premisus.UnitTests;

[Trait("Category", "Unit")]
public sealed class PhotoStorageProvidersTests
{
    private static readonly byte[] ValidJpegBytes = { 0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46 };
    private static readonly byte[] ValidPngBytes = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D };
    private static readonly byte[] ValidWebpBytes =
    {
        (byte)'R', (byte)'I', (byte)'F', (byte)'F', 0x24, 0x00, 0x00, 0x00,
        (byte)'W', (byte)'E', (byte)'B', (byte)'P', 0x56, 0x50, 0x38, 0x20
    };

    private static IOptions<PhotoStorageOptions> CreatePhotoOpts(string contentRoot, string webRoot, string provider = "Local", int expiry = 10) =>
        Options.Create(new PhotoStorageOptions
        {
            Provider = provider,
            SigningKey = "UnitTestDedicatedPhotoSigningSecret32BytesLong!",
            PresignedUrlExpiryMinutes = expiry,
            ContentRootPath = contentRoot,
            WebRootPath = webRoot
        });

    private static IPhotoUrlSigner CreateSigner(IOptions<PhotoStorageOptions>? photoOpts = null) =>
        new HmacPhotoUrlSigner(
            photoOpts ?? Options.Create(new PhotoStorageOptions
            {
                SigningKey = "UnitTestDedicatedPhotoSigningSecret32BytesLong!"
            }));

    private sealed class ListLogger<T> : ILogger<T>
    {
        public readonly List<string> Messages = new();

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            Messages.Add(formatter(state, exception));
        }
    }

    private sealed class NonSeekableStream : Stream
    {
        private readonly MemoryStream _inner;
        public NonSeekableStream(byte[] bytes) => _inner = new MemoryStream(bytes);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            _inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            _inner.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) _inner.Dispose(); base.Dispose(disposing); }
    }

    private sealed class StubHostEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = Environments.Production;
        public string ApplicationName { get; set; } = "RentalAPI";
        public string ContentRootPath { get; set; } = Path.GetTempPath();
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    private sealed class FakeS3Adapter : IS3StorageAdapter
    {
        public PutObjectRequest? LastPutRequest { get; private set; }
        public DeleteObjectRequest? LastDeleteRequest { get; private set; }
        public GetPreSignedUrlRequest? LastPresignRequest { get; private set; }
        public byte[] StoredBytes { get; set; } = ValidPngBytes;
        public string StoredContentType { get; set; } = "image/png";
        public bool ReturnNotFoundOnGet { get; set; }
        public Exception? ThrowOnPut { get; set; }
        public string PresignedHost { get; set; } = "my-bucket.blr1.digitaloceanspaces.com";

        public Task PutObjectAsync(PutObjectRequest request, CancellationToken cancellationToken)
        {
            LastPutRequest = request;
            if (ThrowOnPut is not null)
            {
                throw ThrowOnPut;
            }

            using var copy = new MemoryStream();
            request.InputStream.CopyTo(copy);
            StoredBytes = copy.ToArray();
            StoredContentType = request.ContentType;
            return Task.CompletedTask;
        }

        public Task<PhotoReadResult?> GetObjectAsync(
            string bucketName,
            string key,
            string fallbackContentType,
            CancellationToken cancellationToken)
        {
            if (ReturnNotFoundOnGet)
            {
                return Task.FromResult<PhotoReadResult?>(null);
            }

            return Task.FromResult<PhotoReadResult?>(
                new PhotoReadResult(new MemoryStream(StoredBytes), StoredContentType ?? fallbackContentType));
        }

        public Task<string> GetPreSignedUrlAsync(GetPreSignedUrlRequest request)
        {
            LastPresignRequest = request;
            var scheme = request.Protocol == Protocol.HTTP ? "http" : "https";
            var exp = new DateTimeOffset(request.Expires!.Value.ToUniversalTime()).ToUnixTimeSeconds();
            return Task.FromResult($"{scheme}://{PresignedHost}/{request.Key}?X-Amz-Expires={exp}&X-Amz-Signature=mock");
        }

        public Task DeleteObjectAsync(DeleteObjectRequest request, CancellationToken cancellationToken)
        {
            LastDeleteRequest = request;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeAzureAdapter : IAzureBlobContainerAdapter
    {
        public string? LastUploadedKey { get; private set; }
        public string? LastContentType { get; private set; }
        public byte[] LastUploadedBytes { get; private set; } = Array.Empty<byte>();
        public string? LastDeletedKey { get; private set; }
        public DateTimeOffset? LastSasExpiry { get; private set; }
        public bool ReturnNullOnOpen { get; set; }
        public Exception? ThrowOnUpload { get; set; }

        public Task UploadAsync(string blobKey, Stream content, string contentType, CancellationToken cancellationToken)
        {
            if (ThrowOnUpload is not null)
            {
                throw ThrowOnUpload;
            }

            LastUploadedKey = blobKey;
            LastContentType = contentType;
            using var ms = new MemoryStream();
            content.CopyTo(ms);
            LastUploadedBytes = ms.ToArray();
            return Task.CompletedTask;
        }

        public Task<PhotoReadResult?> OpenReadAsync(string blobKey, string fallbackContentType, CancellationToken cancellationToken)
        {
            if (ReturnNullOnOpen)
            {
                return Task.FromResult<PhotoReadResult?>(null);
            }

            return Task.FromResult<PhotoReadResult?>(
                new PhotoReadResult(new MemoryStream(LastUploadedBytes), LastContentType ?? fallbackContentType));
        }

        public Task<string> GenerateReadOnlySasUrlAsync(string blobKey, DateTimeOffset expiresAtUtc, CancellationToken cancellationToken)
        {
            LastSasExpiry = expiresAtUtc;
            return Task.FromResult(
                $"https://premisusacct.blob.core.windows.net/visitor-photos/{blobKey}?sp=r&se={Uri.EscapeDataString(expiresAtUtc.ToString("O"))}&sig=mocksas");
        }

        public Task DeleteIfExistsAsync(string blobKey, CancellationToken cancellationToken)
        {
            LastDeletedKey = blobKey;
            return Task.CompletedTask;
        }
    }

    // ========================================================================
    // 1. Common upload validation, object key partitioning & DI selection
    // ========================================================================

    [Theory]
    [InlineData("pass.jpg", "image/jpeg", 0)]
    [InlineData("pass.jpeg", "image/jpeg", 0)]
    [InlineData("pass.png", "image/png", 1)]
    [InlineData("pass.webp", "image/webp", 2)]
    public async Task LocalProvider_SavesValidJpegPngAndWebp_UsingSocietyDatePartitionedGuidKeys(
        string fileName,
        string expectedContentType,
        int imageKind)
    {
        var bytes = imageKind switch { 0 => ValidJpegBytes, 1 => ValidPngBytes, _ => ValidWebpBytes };
        var contentRoot = Path.Combine(Path.GetTempPath(), $"c_{Guid.NewGuid():N}");
        var photoRoot = Path.Combine(Path.GetTempPath(), $"p_{Guid.NewGuid():N}");
        var logger = new ListLogger<LocalPhotoStorageService>();

        try
        {
            var photoOpts = CreatePhotoOpts(contentRoot, Path.Combine(contentRoot, "wwwroot"));
            var localOpts = Options.Create(new LocalStorageOptions { RootPath = photoRoot });
            var signer = CreateSigner(photoOpts);
            var sut = new LocalPhotoStorageService(photoOpts, localOpts, signer, new LegacyLocalPhotoFallback(photoOpts, localOpts, signer), logger);

            var timestamp = new DateTimeOffset(2027, 4, 15, 10, 0, 0, TimeSpan.Zero);
            var upload1 = await sut.SaveAsync(new PhotoUploadRequest(
                new FileUploadPayload(new MemoryStream(bytes), "../../evil/" + fileName, "image/png", bytes.Length),
                SocietyId: 12,
                UploadedAtUtc: timestamp));
            var upload2 = await sut.SaveAsync(new PhotoUploadRequest(
                new FileUploadPayload(new MemoryStream(bytes), fileName, expectedContentType, bytes.Length),
                SocietyId: 12,
                UploadedAtUtc: timestamp));

            upload1.Should().NotBeNull();
            upload2.Should().NotBeNull();
            upload1!.ContentType.Should().Be(expectedContentType);
            upload1.SizeBytes.Should().Be(bytes.Length);
            upload1.ObjectKey.Should().MatchRegex(@"^societies/12/visitors/2027/04/[0-9a-f]{32}\.(jpg|jpeg|png|webp)$");
            upload1.ObjectKey.Should().NotContain("evil");
            upload2!.ObjectKey.Should().NotBe(upload1.ObjectKey);

            var expectedDiskPath = Path.Combine(photoRoot, upload1.ObjectKey.Replace('/', Path.DirectorySeparatorChar));
            File.Exists(expectedDiskPath).Should().BeTrue();
            expectedDiskPath.StartsWith(Path.Combine(contentRoot, "wwwroot"), StringComparison.OrdinalIgnoreCase).Should().BeFalse();

            var signedUrl = await sut.GetReadUrlAsync(upload1.ObjectKey);
            signedUrl.Should().StartWith($"/api/Visitor/photos/{upload1.ObjectKey}?exp=");
            logger.Messages.Should().ContainSingle(m => m.Contains(upload1.ObjectKey));
            logger.Messages.Should().NotContain(m => m.Contains("sig="));
        }
        finally
        {
            if (Directory.Exists(contentRoot)) Directory.Delete(contentRoot, true);
            if (Directory.Exists(photoRoot)) Directory.Delete(photoRoot, true);
        }
    }

    [Fact]
    public async Task UploadValidation_RejectsInvalidExtensionSpoofedBytesEmptyFileAndOver5MbWithoutOom()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), $"v_{Guid.NewGuid():N}");
        var photoOpts = CreatePhotoOpts(contentRoot, string.Empty);
        var localOpts = Options.Create(new LocalStorageOptions { RootPath = contentRoot });
        var signer = CreateSigner(photoOpts);
        var sut = new LocalPhotoStorageService(photoOpts, localOpts, signer, new LegacyLocalPhotoFallback(photoOpts, localOpts, signer));

        try
        {
            // Invalid extension
            await FluentActions.Invoking(() => sut.SaveAsync(new PhotoUploadRequest(
                new FileUploadPayload(new MemoryStream(ValidPngBytes), "photo.gif", "image/gif", ValidPngBytes.Length), 1)))
                .Should().ThrowAsync<InvalidOperationException>().WithMessage("*Only JPG, PNG, or WEBP*");

            // Empty
            await FluentActions.Invoking(() => sut.SaveAsync(new PhotoUploadRequest(
                new FileUploadPayload(new MemoryStream(Array.Empty<byte>()), "empty.png", "image/png", 0), 1)))
                .Should().ThrowAsync<InvalidOperationException>().WithMessage("*empty*");

            // Declared > 5 MB
            await FluentActions.Invoking(() => sut.SaveAsync(new PhotoUploadRequest(
                new FileUploadPayload(new MemoryStream(ValidPngBytes), "big.png", "image/png", 5 * 1024 * 1024 + 1), 1)))
                .Should().ThrowAsync<InvalidOperationException>().WithMessage("*5 MB*");

            // Non-seekable stream claiming 100 bytes but sending > 5 MB
            var oversizedBytes = new byte[5 * 1024 * 1024 + 16];
            Array.Copy(ValidPngBytes, oversizedBytes, ValidPngBytes.Length);
            await FluentActions.Invoking(() => sut.SaveAsync(new PhotoUploadRequest(
                new FileUploadPayload(new NonSeekableStream(oversizedBytes), "stream.png", "image/png", 100), 1)))
                .Should().ThrowAsync<InvalidOperationException>().WithMessage("*5 MB*");

            // Spoofed PNG uploaded as .jpg
            await FluentActions.Invoking(() => sut.SaveAsync(new PhotoUploadRequest(
                new FileUploadPayload(new MemoryStream(ValidPngBytes), "fake.jpg", "image/jpeg", ValidPngBytes.Length), 1)))
                .Should().ThrowAsync<InvalidOperationException>().WithMessage("*does not match a valid*");
        }
        finally
        {
            if (Directory.Exists(contentRoot)) Directory.Delete(contentRoot, true);
        }
    }

    [Theory]
    [InlineData("Local", typeof(LocalPhotoStorageService))]
    [InlineData("S3", typeof(S3PhotoStorageService))]
    [InlineData("AzureBlob", typeof(AzureBlobPhotoStorageService))]
    public void DependencyInjection_RegistersOnlyConfiguredPhotoStorageProvider(string provider, Type expectedType)
    {
        var values = new Dictionary<string, string?>
        {
            ["DatabaseProvider"] = "InMemory",
            ["Jwt:Key"] = "UnitTestSecretKeyForPhotoSigningAtLeast32Bytes!",
            ["PhotoStorage:Provider"] = provider,
            ["S3Storage:BucketName"] = "test-bucket",
            ["S3Storage:Region"] = "blr1",
            ["S3Storage:ServiceUrl"] = "https://blr1.digitaloceanspaces.com",
            ["S3Storage:AccessKey"] = "test-access-key",
            ["S3Storage:SecretKey"] = "test-secret-key",
            ["AzureStorage:ContainerName"] = "visitor-photos",
            ["AzureStorage:ServiceUri"] = "https://premisustest.blob.core.windows.net",
            ["AzureStorage:UseManagedIdentity"] = "true"
        };

        var config = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions();
        services.Configure<JwtSettings>(config.GetSection("Jwt"));
        services.AddInfrastructure(config);

        using var sp = services.BuildServiceProvider();
        var registered = sp.GetServices<IPhotoStorageService>().ToList();
        registered.Should().ContainSingle();
        registered[0].Should().BeOfType(expectedType);
    }

    [Fact]
    public void ConfigurationValidation_FailsFastOnInvalidConfig_WithoutLeakingSecrets()
    {
        var s3Secret = "TOP_SECRET_S3_KEY_DO_NOT_LEAK";
        var azConn = "DefaultEndpointsProtocol=https;AccountName=acct;AccountKey=TOP_SECRET_AZ_KEY_DO_NOT_LEAK==;EndpointSuffix=core.windows.net";

        // Unknown provider
        var badProviderConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DatabaseProvider"] = "InMemory",
            ["Cors:AllowedOrigins:0"] = "https://app.prmisus360.com",
            ["PhotoStorage:SigningKey"] = "DedicatedPhotoSigningKeyAtLeast32BytesLong!",
            ["PhotoStorage:Provider"] = "Dropbox"
        }).Build();

        FluentActions.Invoking(() =>
            ServiceExtensions.ValidateRuntimeConfiguration(badProviderConfig, new StubHostEnvironment()))
            .Should().Throw<InvalidOperationException>().WithMessage("*not supported*");

        // Missing dedicated PhotoStorage:SigningKey in Production rejected
        var missingSigningKeyConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DatabaseProvider"] = "InMemory",
            ["Cors:AllowedOrigins:0"] = "https://app.prmisus360.com",
            ["PhotoStorage:Provider"] = "Local"
        }).Build();

        FluentActions.Invoking(() =>
            ServiceExtensions.ValidateRuntimeConfiguration(missingSigningKeyConfig, new StubHostEnvironment()))
            .Should().Throw<InvalidOperationException>().WithMessage("*PhotoStorage:SigningKey*");

        // Reusing Jwt:Key as PhotoStorage:SigningKey rejected
        var reusedJwtKey = "SharedKeyThatMustNeverBeReused32BytesLong!";
        var reusedKeyConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DatabaseProvider"] = "InMemory",
            ["Cors:AllowedOrigins:0"] = "https://app.prmisus360.com",
            ["Jwt:Key"] = reusedJwtKey,
            ["PhotoStorage:SigningKey"] = reusedJwtKey,
            ["PhotoStorage:Provider"] = "Local"
        }).Build();

        var reusedEx = FluentActions.Invoking(() =>
            ServiceExtensions.ValidateRuntimeConfiguration(reusedKeyConfig, new StubHostEnvironment()))
            .Should().Throw<InvalidOperationException>().Which;
        reusedEx.Message.Should().Contain("separate from Jwt:Key").And.NotContain(reusedJwtKey);

        // Partial S3 key pair: error must NOT leak secret
        var partialS3Config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DatabaseProvider"] = "InMemory",
            ["Cors:AllowedOrigins:0"] = "https://app.prmisus360.com",
            ["PhotoStorage:SigningKey"] = "DedicatedPhotoSigningKeyAtLeast32BytesLong!",
            ["PhotoStorage:Provider"] = "S3",
            ["S3Storage:BucketName"] = "bucket",
            ["S3Storage:Region"] = "ap-south-1",
            ["S3Storage:SecretKey"] = s3Secret
        }).Build();

        var s3Ex = FluentActions.Invoking(() =>
            ServiceExtensions.ValidateRuntimeConfiguration(partialS3Config, new StubHostEnvironment()))
            .Should().Throw<InvalidOperationException>().Which;
        s3Ex.Message.Should().NotContain(s3Secret);

        // S3 non-HTTPS endpoint in production rejected
        var httpS3Config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DatabaseProvider"] = "InMemory",
            ["Cors:AllowedOrigins:0"] = "https://app.prmisus360.com",
            ["PhotoStorage:SigningKey"] = "DedicatedPhotoSigningKeyAtLeast32BytesLong!",
            ["PhotoStorage:Provider"] = "S3",
            ["S3Storage:BucketName"] = "bucket",
            ["S3Storage:Region"] = "blr1",
            ["S3Storage:ServiceUrl"] = "http://blr1.digitaloceanspaces.com",
            ["S3Storage:AccessKey"] = "key",
            ["S3Storage:SecretKey"] = s3Secret
        }).Build();

        FluentActions.Invoking(() =>
            ServiceExtensions.ValidateRuntimeConfiguration(httpS3Config, new StubHostEnvironment()))
            .Should().Throw<InvalidOperationException>().WithMessage("*HTTPS*");

        // Azure missing auth fails without exposing connection string; expiry > 15 min fails
        var badAzureConfig = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["DatabaseProvider"] = "InMemory",
            ["Cors:AllowedOrigins:0"] = "https://app.prmisus360.com",
            ["PhotoStorage:SigningKey"] = "DedicatedPhotoSigningKeyAtLeast32BytesLong!",
            ["PhotoStorage:Provider"] = "AzureBlob",
            ["AzureStorage:ContainerName"] = "visitor-photos",
            ["AzureStorage:ConnectionString"] = azConn,
            ["AzureStorage:PresignedUrlExpiryMinutes"] = "16"
        }).Build();

        var azEx = FluentActions.Invoking(() =>
            ServiceExtensions.ValidateRuntimeConfiguration(badAzureConfig, new StubHostEnvironment()))
            .Should().Throw<InvalidOperationException>().Which;
        azEx.Message.Should().Contain("between 1 and 15").And.NotContain(azConn);

        // Local RootPath inside wwwroot rejected
        var root = Path.Combine(Path.GetTempPath(), $"web_{Guid.NewGuid():N}");
        var localInsideRoot = new PhotoStorageOptions { Provider = "Local", ContentRootPath = root, WebRootPath = Path.Combine(root, "wwwroot") };
        var localBad = new LocalStorageOptions { RootPath = Path.Combine(root, "wwwroot", "uploads") };
        FluentActions.Invoking(() =>
            PhotoStorageConfigurationValidator.Validate(localInsideRoot, localBad, new S3StorageOptions(), new AzureStorageOptions()))
            .Should().Throw<InvalidOperationException>().WithMessage("*outside the public web root*");
    }

    // ========================================================================
    // 2. Local provider path traversal prevention & legacy fallback
    // ========================================================================

    [Fact]
    public async Task LocalProvider_PreventsTraversal_AndPreservesLegacyAppDataAndWwwrootReads()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), $"c_{Guid.NewGuid():N}");
        var webRoot = Path.Combine(contentRoot, "wwwroot");
        var photoRoot = Path.Combine(Path.GetTempPath(), $"p_{Guid.NewGuid():N}");

        try
        {
            var appDataLegacyDir = Path.Combine(contentRoot, "App_Data", "uploads", "visitors");
            var wwwrootLegacyDir = Path.Combine(webRoot, "uploads", "visitors");
            Directory.CreateDirectory(appDataLegacyDir);
            Directory.CreateDirectory(wwwrootLegacyDir);

            await File.WriteAllBytesAsync(Path.Combine(appDataLegacyDir, "legacy_app.png"), ValidPngBytes);
            await File.WriteAllBytesAsync(Path.Combine(wwwrootLegacyDir, "legacy_web.jpg"), ValidJpegBytes);

            var photoOpts = CreatePhotoOpts(contentRoot, webRoot);
            var localOpts = Options.Create(new LocalStorageOptions { RootPath = photoRoot });
            var signer = CreateSigner(photoOpts);
            var sut = new LocalPhotoStorageService(photoOpts, localOpts, signer, new LegacyLocalPhotoFallback(photoOpts, localOpts, signer));

            // Traversal attempts return null
            (await sut.OpenReadAsync("../appsettings.json")).Should().BeNull();
            (await sut.OpenReadAsync("societies/1/visitors/2027/01/../../secrets.json")).Should().BeNull();
            (await sut.OpenReadAsync(@"societies\1\visitors\2027\01\abc.png")).Should().BeNull();

            // Legacy reads succeed from both App_Data and wwwroot
            using (var appRead = await sut.OpenReadAsync("/uploads/visitors/legacy_app.png"))
            {
                appRead.Should().NotBeNull();
                appRead!.ContentType.Should().Be("image/png");
            }

            using (var webRead = await sut.OpenReadAsync("/uploads/visitors/legacy_web.jpg"))
            {
                webRead.Should().NotBeNull();
                webRead!.ContentType.Should().Be("image/jpeg");
            }
        }
        finally
        {
            if (Directory.Exists(contentRoot)) Directory.Delete(contentRoot, true);
            if (Directory.Exists(photoRoot)) Directory.Delete(photoRoot, true);
        }
    }

    // ========================================================================
    // 3. S3 / DigitalOcean Spaces provider & endpoint configuration
    // ========================================================================

    [Fact]
    public async Task S3Config_SupportsAwsRegionEndpointAndDigitalOceanSpacesPresigningOffline()
    {
        var awsOptions = new S3StorageOptions
        {
            BucketName = "aws-bucket",
            Region = "ap-south-1",
            AccessKey = "TEST_AWS_KEY",
            SecretKey = "TEST_AWS_SECRET"
        };
        var awsConfig = S3PhotoStorageService.BuildAmazonS3Config(awsOptions);
        awsConfig.RegionEndpoint.Should().Be(RegionEndpoint.APSouth1);
        awsConfig.ServiceURL.Should().BeNull();

        using (var awsClient = S3PhotoStorageService.CreateClient(awsOptions))
        {
            var awsUrl = await awsClient.GetPreSignedURLAsync(new GetPreSignedUrlRequest
            {
                BucketName = "aws-bucket",
                Key = "societies/1/visitors/2027/01/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.png",
                Verb = HttpVerb.GET,
                Protocol = Protocol.HTTPS,
                Expires = DateTime.UtcNow.AddMinutes(10)
            });
            awsUrl.Should().StartWith("https://aws-bucket.s3.ap-south-1.amazonaws.com/");
            awsUrl.Should().Contain("X-Amz-Signature=");
        }

        var spacesOptions = new S3StorageOptions
        {
            BucketName = "prmisus-photos",
            Region = "blr1",
            ServiceUrl = "https://blr1.digitaloceanspaces.com/",
            AccessKey = "TEST_DO_KEY",
            SecretKey = "TEST_DO_SECRET",
            ForcePathStyle = false
        };
        var spacesConfig = S3PhotoStorageService.BuildAmazonS3Config(spacesOptions);
        spacesConfig.ServiceURL.Should().Be("https://blr1.digitaloceanspaces.com/");
        spacesConfig.AuthenticationRegion.Should().Be("blr1");
        spacesConfig.RegionEndpoint.Should().BeNull();
        spacesConfig.UseHttp.Should().BeFalse();
        spacesConfig.ForcePathStyle.Should().BeFalse();

        using var spacesClient = S3PhotoStorageService.CreateClient(spacesOptions);
        var spacesUrl = await spacesClient.GetPreSignedURLAsync(new GetPreSignedUrlRequest
        {
            BucketName = "prmisus-photos",
            Key = "societies/1/visitors/2027/01/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.png",
            Verb = HttpVerb.GET,
            Protocol = Protocol.HTTPS,
            Expires = DateTime.UtcNow.AddMinutes(10)
        });
        spacesUrl.Should().StartWith("https://prmisus-photos.blr1.digitaloceanspaces.com/");
        spacesUrl.Should().Contain("X-Amz-Signature=");
    }

    [Fact]
    public async Task S3Provider_UploadsPrivately_GeneratesShortLivedPresignedGetUrl_Deletes_AndFallsBackForLegacyLocalPhotos()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), $"s3_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(contentRoot, "App_Data", "uploads", "visitors"));
        await File.WriteAllBytesAsync(Path.Combine(contentRoot, "App_Data", "uploads", "visitors", "old123.png"), ValidPngBytes);

        try
        {
            var adapter = new FakeS3Adapter();
            var photoOpts = CreatePhotoOpts(contentRoot, string.Empty, provider: "S3");
            var localOpts = Options.Create(new LocalStorageOptions());
            var signer = CreateSigner(photoOpts);
            var fallback = new LegacyLocalPhotoFallback(photoOpts, localOpts, signer);
            var s3Opts = Options.Create(new S3StorageOptions
            {
                BucketName = "prmisus-private",
                Region = "blr1",
                ServiceUrl = "https://blr1.digitaloceanspaces.com",
                AccessKey = "DO_KEY",
                SecretKey = "DO_SECRET_NEVER_LOGGED",
                PresignedUrlExpiryMinutes = 10
            });
            var logger = new ListLogger<S3PhotoStorageService>();
            var sut = new S3PhotoStorageService(adapter, s3Opts, fallback, logger);

            var uploaded = await sut.SaveAsync(new PhotoUploadRequest(
                new FileUploadPayload(new MemoryStream(ValidWebpBytes), "gate.webp", "image/webp", ValidWebpBytes.Length),
                SocietyId: 5));

            uploaded.Should().NotBeNull();
            uploaded!.ObjectKey.Should().MatchRegex(@"^societies/5/visitors/\d{4}/\d{2}/[0-9a-f]{32}\.webp$");
            adapter.LastPutRequest!.BucketName.Should().Be("prmisus-private");
            adapter.LastPutRequest.Key.Should().Be(uploaded.ObjectKey);
            adapter.LastPutRequest.CannedACL.Should().BeNull();
            adapter.LastPutRequest.ContentType.Should().Be("image/webp");

            var presigned = await sut.GetReadUrlAsync(uploaded.ObjectKey);
            presigned.Should().StartWith($"https://my-bucket.blr1.digitaloceanspaces.com/{uploaded.ObjectKey}?");
            adapter.LastPresignRequest!.Verb.Should().Be(HttpVerb.GET);
            adapter.LastPresignRequest.Protocol.Should().Be(Protocol.HTTPS);
            adapter.LastPresignRequest.Expires!.Value.Should().BeAfter(DateTime.UtcNow.AddMinutes(8))
                .And.BeBefore(DateTime.UtcNow.AddMinutes(12));

            // No credentials or presigned URL in logs
            logger.Messages.Should().NotContain(m => m.Contains("DO_SECRET") || m.Contains("X-Amz-Signature"));

            // Read & missing key handling
            using (var read = await sut.OpenReadAsync(uploaded.ObjectKey))
            {
                read.Should().NotBeNull();
                read!.Stream.Length.Should().Be(ValidWebpBytes.Length);
            }

            adapter.ReturnNotFoundOnGet = true;
            (await sut.OpenReadAsync(uploaded.ObjectKey)).Should().BeNull();

            // Delete object
            await sut.DeleteAsync(uploaded.ObjectKey);
            adapter.LastDeleteRequest!.Key.Should().Be(uploaded.ObjectKey);

            // Legacy local compatibility while S3 is active:
            var legacySignedUrl = await sut.GetReadUrlAsync("/uploads/visitors/old123.png");
            legacySignedUrl.Should().StartWith("/api/Visitor/photos/old123.png?exp=");
            using (var legacyRead = await sut.OpenReadAsync("/uploads/visitors/old123.png"))
            {
                legacyRead.Should().NotBeNull();
                legacyRead!.ContentType.Should().Be("image/png");
            }

            // Legacy cleanup protection + S3 failure propagation
            await sut.DeleteAsync("/uploads/visitors/old123.png");
            File.Exists(Path.Combine(contentRoot, "App_Data", "uploads", "visitors", "old123.png")).Should().BeTrue();

            adapter.ThrowOnPut = new AmazonS3Exception("S3 temporary outage");
            await FluentActions.Invoking(() => sut.SaveAsync(new PhotoUploadRequest(
                new FileUploadPayload(new MemoryStream(ValidPngBytes), "retry.png", "image/png", ValidPngBytes.Length), 5)))
                .Should().ThrowAsync<AmazonS3Exception>();
        }
        finally
        {
            if (Directory.Exists(contentRoot)) Directory.Delete(contentRoot, true);
        }
    }

    // ========================================================================
    // 4. Azure Blob Storage provider (private container, SAS, managed identity config, legacy fallback)
    // ========================================================================

    [Fact]
    public async Task AzureBlobProvider_UploadsReadsGeneratesSasDeletes_AndFallsBackForLegacyLocalPhotos()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), $"az_{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(contentRoot, "App_Data", "uploads", "visitors"));
        await File.WriteAllBytesAsync(Path.Combine(contentRoot, "App_Data", "uploads", "visitors", "legacy_az.jpg"), ValidJpegBytes);

        try
        {
            var adapter = new FakeAzureAdapter();
            var photoOpts = CreatePhotoOpts(contentRoot, string.Empty, provider: "AzureBlob");
            var localOpts = Options.Create(new LocalStorageOptions());
            var signer = CreateSigner(photoOpts);
            var fallback = new LegacyLocalPhotoFallback(photoOpts, localOpts, signer);
            var azOpts = Options.Create(new AzureStorageOptions
            {
                ServiceUri = "https://premisusacct.blob.core.windows.net",
                ContainerName = "visitor-photos",
                UseManagedIdentity = true,
                PresignedUrlExpiryMinutes = 10
            });
            var logger = new ListLogger<AzureBlobPhotoStorageService>();
            var sut = new AzureBlobPhotoStorageService(adapter, azOpts, fallback, logger);

            var uploaded = await sut.SaveAsync(new PhotoUploadRequest(
                new FileUploadPayload(new MemoryStream(ValidJpegBytes), "entry.jpg", "image/jpeg", ValidJpegBytes.Length),
                SocietyId: 3));

            uploaded.Should().NotBeNull();
            adapter.LastUploadedKey.Should().Be(uploaded!.ObjectKey);
            adapter.LastContentType.Should().Be("image/jpeg");

            var sasUrl = await sut.GetReadUrlAsync(uploaded.ObjectKey);
            sasUrl.Should().StartWith($"https://premisusacct.blob.core.windows.net/visitor-photos/{uploaded.ObjectKey}?sp=r");
            adapter.LastSasExpiry!.Value.Should().BeAfter(DateTimeOffset.UtcNow.AddMinutes(8))
                .And.BeBefore(DateTimeOffset.UtcNow.AddMinutes(12));

            logger.Messages.Should().NotContain(m => m.Contains("sig=") || m.Contains("mocksas"));

            using (var read = await sut.OpenReadAsync(uploaded.ObjectKey))
            {
                read.Should().NotBeNull();
                read!.Stream.Length.Should().Be(ValidJpegBytes.Length);
            }

            adapter.ReturnNullOnOpen = true;
            (await sut.OpenReadAsync(uploaded.ObjectKey)).Should().BeNull();

            await sut.DeleteAsync(uploaded.ObjectKey);
            adapter.LastDeletedKey.Should().Be(uploaded.ObjectKey);

            // Legacy local compatibility while AzureBlob is active
            var legacyUrl = await sut.GetReadUrlAsync("/uploads/visitors/legacy_az.jpg");
            legacyUrl.Should().StartWith("/api/Visitor/photos/legacy_az.jpg?exp=");
            using (var legacyRead = await sut.OpenReadAsync("/uploads/visitors/legacy_az.jpg"))
            {
                legacyRead.Should().NotBeNull();
                legacyRead!.ContentType.Should().Be("image/jpeg");
            }

            // Failure handling
            adapter.ThrowOnUpload = new Azure.RequestFailedException(503, "Storage throttled");
            await FluentActions.Invoking(() => sut.SaveAsync(new PhotoUploadRequest(
                new FileUploadPayload(new MemoryStream(ValidPngBytes), "err.png", "image/png", ValidPngBytes.Length), 3)))
                .Should().ThrowAsync<Azure.RequestFailedException>();

            // Managed Identity SDK client instantiation without live Azure call
            var managedClient = AzureBlobSdkContainerAdapter.CreateServiceClient(azOpts.Value);
            managedClient.Uri.ToString().Should().Be("https://premisusacct.blob.core.windows.net/");
        }
        finally
        {
            if (Directory.Exists(contentRoot)) Directory.Delete(contentRoot, true);
        }
    }

    // ========================================================================
    // 5. Role & society tenant isolation in VisitorQueryService.CanReadPhotoAsync
    // ========================================================================

    [Fact]
    public async Task VisitorQueryService_CanReadPhotoAsync_EnforcesSocietyAndResidentAuthorizationAcrossNewAndLegacyKeys()
    {
        var repo = new AuthTestVisitorRepo();
        var sut = new VisitorQueryService(repo);

        // Resident 6 -> owns society 1 photo req10 (new key) and legacy req11; cannot read req20 (another resident in society 1) or req30 (society 2)
        (await sut.CanReadPhotoAsync(6, "societies/1/visitors/2027/01/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.png", CancellationToken.None)).Should().BeTrue();
        (await sut.CanReadPhotoAsync(6, "legacy_r6.jpg", CancellationToken.None)).Should().BeTrue();
        (await sut.CanReadPhotoAsync(6, "societies/1/visitors/2027/01/bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb.png", CancellationToken.None)).Should().BeFalse();
        (await sut.CanReadPhotoAsync(6, "societies/2/visitors/2027/01/cccccccccccccccccccccccccccccccc.png", CancellationToken.None)).Should().BeFalse();

        // Security 4 (Society 1) & SocietyAdmin 2 (Society 1) -> can access society 1 photos, denied society 2
        (await sut.CanReadPhotoAsync(4, "societies/1/visitors/2027/01/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.png", CancellationToken.None)).Should().BeTrue();
        (await sut.CanReadPhotoAsync(2, "societies/1/visitors/2027/01/bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb.png", CancellationToken.None)).Should().BeTrue();
        (await sut.CanReadPhotoAsync(2, "legacy_r6.jpg", CancellationToken.None)).Should().BeTrue();
        (await sut.CanReadPhotoAsync(2, "societies/2/visitors/2027/01/cccccccccccccccccccccccccccccccc.png", CancellationToken.None)).Should().BeFalse();
        (await sut.CanReadPhotoAsync(4, "societies/2/visitors/2027/01/cccccccccccccccccccccccccccccccc.png", CancellationToken.None)).Should().BeFalse();

        // PMAdmin (SuperAdmin 1) -> global authorization
        (await sut.CanReadPhotoAsync(1, "societies/1/visitors/2027/01/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.png", CancellationToken.None)).Should().BeTrue();
        (await sut.CanReadPhotoAsync(1, "societies/2/visitors/2027/01/cccccccccccccccccccccccccccccccc.png", CancellationToken.None)).Should().BeTrue();

        // Arbitrary unpersisted / traversal keys -> rejected for everyone including SuperAdmin
        (await sut.CanReadPhotoAsync(1, "societies/2/visitors/2027/01/dddddddddddddddddddddddddddddddd.png", CancellationToken.None)).Should().BeFalse();
        (await sut.CanReadPhotoAsync(1, "../appsettings.json", CancellationToken.None)).Should().BeFalse();
    }

    private sealed class AuthTestVisitorRepo : IVisitorRepository
    {
        private readonly List<(string Key, int ResidentId, int SocietyId)> _photos = new()
        {
            ("societies/1/visitors/2027/01/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa.png", 50, 1),
            ("/uploads/visitors/legacy_r6.jpg", 50, 1),
            ("societies/1/visitors/2027/01/bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb.png", 51, 1),
            ("societies/2/visitors/2027/01/cccccccccccccccccccccccccccccccc.png", 60, 2)
        };

        public Task<bool> HasPhotoAsync(string storedPath, int? residentId, int? societyId, CancellationToken cancellationToken) =>
            Task.FromResult(_photos.Any(p =>
                p.Key == storedPath &&
                (!residentId.HasValue || p.ResidentId == residentId.Value) &&
                (!societyId.HasValue || p.SocietyId == societyId.Value)));

        public Task<SysmUser?> GetActiveUserWithRoleAsync(int sysmUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult<SysmUser?>(sysmUserId switch
            {
                1 => new SysmUser { Id = 1, Role = AppRoles.SuperAdmin, IsActive = true },
                2 => new SysmUser { Id = 2, Email = "admin1@soc.test", Role = AppRoles.SocietyAdmin, IsActive = true },
                4 => new SysmUser { Id = 4, Role = AppRoles.Security, IsActive = true },
                6 => new SysmUser { Id = 6, Role = AppRoles.Resident, IsActive = true },
                _ => null
            });

        public Task<Resident?> GetResidentBySysmUserIdAsync(int sysmUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult<Resident?>(sysmUserId == 6 ? new Resident { Id = 50, UserId = 6, Status = "Approved" } : null);

        public Task<int?> GetActiveSecuritySocietyIdAsync(int sysmUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult<int?>(sysmUserId == 4 ? 1 : null);

        public Task<int?> GetActiveSocietyAdminSocietyIdAsync(SysmUser user, CancellationToken cancellationToken = default) =>
            Task.FromResult<int?>(user.Id == 2 ? 1 : null);

        public Task<VisitorStatus?> GetStatusByCodeAsync(string normalizedCode, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<ResidentFlatMapping>> GetActiveResidentFlatMappingsWithConfigAsync(int residentId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PmSocietyWingFlatConfig?> GetActiveFlatConfigInSocietyAsync(int configId, int societyId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<PmSocietyWingFlatConfig?> GetActiveFlatConfigByHierarchyAsync(int societyId, int wingId, int floorId, int flatId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<ResidentFlatMapping>> GetActiveApprovedResidentMappingsForConfigAsync(int configId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<ResidentFlatMapping>> GetActiveApprovedResidentMappingsByUnitAsync(int societyId, string normalizedWing, string flatCode, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<int>> GetActiveFlatConfigIdsByUnitAsync(int societyId, string normalizedWing, string flatCode, int? floorId = null, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<ResidentFlatMapping>> GetActiveApprovedResidentMappingsByUnitAsync(int societyId, string normalizedWing, string flatCode, int? floorId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddVisitorRequestAsync(VisitorRequest request, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<VisitorRequest?> GetResidentOwnedRequestForUpdateAsync(int requestId, int residentId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<VisitorRequest?> GetSocietyRequestForUpdateAsync(int requestId, int societyId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<VisitorRequest?> GetSocietyRequestWithConfigForUpdateAsync(int requestId, int societyId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<VisitorRequest?> GetRequestWithDetailsByIdAsync(int requestId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> HasActiveVisitAsync(int visitorRequestId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<VisitorVisit?> GetActiveVisitForUpdateAsync(int visitorRequestId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task AddVisitorVisitAsync(VisitorVisit visit, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<VisitorRequest>> GetResidentRequestsWithDetailsAsync(int residentId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<VisitorRequest>> GetGateRequestsWithDetailsAsync(int societyId, int pendingStatusId, int approvedStatusId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<VisitorVisit>> GetActiveVisitsWithRequestDetailsAsync(int? societyId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<VisitorRequest>> GetSocietyHistoryWithDetailsAsync(int? societyId, string? normalizedStatus, string? normalizedVisitType, int page, int pageSize, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<WingDto>> GetSocietyWingsAsync(int societyId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<bool> ActiveWingBelongsToSocietyAsync(int societyId, int wingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<FloorDto>> GetSocietyFloorsAsync(int societyId, int wingId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
        public Task<List<FlatDto>> GetSocietyFlatsAsync(int societyId, int wingId, int floorId, CancellationToken cancellationToken = default) => throw new NotImplementedException();
    }
}
