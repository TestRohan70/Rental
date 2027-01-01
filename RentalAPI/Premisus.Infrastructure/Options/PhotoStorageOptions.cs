using Microsoft.Extensions.Configuration;
using System;

namespace Premisus.Infrastructure.Options;

public static class PhotoStorageProviders
{
    public const string Local = "Local";
    public const string S3 = "S3";
    public const string AzureBlob = "AzureBlob";
}

public sealed class PhotoStorageOptions
{
    public const int DefaultPresignedUrlExpiryMinutes = 10;
    public const int MaxAllowedPresignedUrlExpiryMinutes = 15;

    public string Provider { get; set; } = PhotoStorageProviders.Local;
    public string SigningKey { get; set; } = string.Empty;
    public int PresignedUrlExpiryMinutes { get; set; } = DefaultPresignedUrlExpiryMinutes;
    public string ContentRootPath { get; set; } = string.Empty;
    public string WebRootPath { get; set; } = string.Empty;
}

public sealed class LocalStorageOptions
{
    public string RootPath { get; set; } = string.Empty;
}

public sealed class S3StorageOptions
{
    public string ServiceUrl { get; set; } = string.Empty;
    public string Region { get; set; } = string.Empty;
    public string BucketName { get; set; } = string.Empty;
    public string AccessKey { get; set; } = string.Empty;
    public string SecretKey { get; set; } = string.Empty;
    public bool UseIamRole { get; set; }
    public bool ForcePathStyle { get; set; }
    public int PresignedUrlExpiryMinutes { get; set; } = PhotoStorageOptions.DefaultPresignedUrlExpiryMinutes;
}

public sealed class AzureStorageOptions
{
    public string ServiceUri { get; set; } = string.Empty;
    public string ConnectionString { get; set; } = string.Empty;
    public string ContainerName { get; set; } = "visitor-photos";
    public bool UseManagedIdentity { get; set; }
    public int PresignedUrlExpiryMinutes { get; set; } = PhotoStorageOptions.DefaultPresignedUrlExpiryMinutes;
}

public static class PhotoStorageConfigurationValidator
{
    public static (
        PhotoStorageOptions Photo,
        LocalStorageOptions Local,
        S3StorageOptions S3,
        AzureStorageOptions Azure) BindOptions(
        IConfiguration configuration,
        string contentRootPath = "",
        string webRootPath = "")
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var photo = new PhotoStorageOptions
        {
            Provider = NormalizeProvider(configuration["PhotoStorage:Provider"]),
            SigningKey = configuration["PhotoStorage:SigningKey"] ?? string.Empty,
            PresignedUrlExpiryMinutes = ParseIntOrDefault(
                configuration["PhotoStorage:PresignedUrlExpiryMinutes"],
                PhotoStorageOptions.DefaultPresignedUrlExpiryMinutes),
            ContentRootPath = contentRootPath,
            WebRootPath = webRootPath
        };

        var local = new LocalStorageOptions
        {
            RootPath = configuration["LocalStorage:RootPath"] ?? string.Empty
        };

        var s3 = new S3StorageOptions
        {
            ServiceUrl = configuration["S3Storage:ServiceUrl"] ?? string.Empty,
            Region = configuration["S3Storage:Region"] ?? string.Empty,
            BucketName = configuration["S3Storage:BucketName"] ?? string.Empty,
            AccessKey = configuration["S3Storage:AccessKey"] ?? string.Empty,
            SecretKey = configuration["S3Storage:SecretKey"] ?? string.Empty,
            UseIamRole = ParseBoolOrDefault(configuration["S3Storage:UseIamRole"], false),
            ForcePathStyle = ParseBoolOrDefault(configuration["S3Storage:ForcePathStyle"], false),
            PresignedUrlExpiryMinutes = ParseIntOrDefault(
                configuration["S3Storage:PresignedUrlExpiryMinutes"],
                photo.PresignedUrlExpiryMinutes)
        };

        var azure = new AzureStorageOptions
        {
            ServiceUri = configuration["AzureStorage:ServiceUri"] ?? string.Empty,
            ConnectionString = configuration["AzureStorage:ConnectionString"] ?? string.Empty,
            ContainerName = string.IsNullOrWhiteSpace(configuration["AzureStorage:ContainerName"])
                ? "visitor-photos"
                : configuration["AzureStorage:ContainerName"]!,
            UseManagedIdentity = ParseBoolOrDefault(configuration["AzureStorage:UseManagedIdentity"], false),
            PresignedUrlExpiryMinutes = ParseIntOrDefault(
                configuration["AzureStorage:PresignedUrlExpiryMinutes"],
                photo.PresignedUrlExpiryMinutes)
        };

        return (photo, local, s3, azure);
    }

    private static int ParseIntOrDefault(string? raw, int fallback) =>
        int.TryParse(raw, out var parsed) ? parsed : fallback;

    private static bool ParseBoolOrDefault(string? raw, bool fallback) =>
        bool.TryParse(raw, out var parsed) ? parsed : fallback;

    public static string NormalizeProvider(string? rawProvider)
    {
        if (string.IsNullOrWhiteSpace(rawProvider))
        {
            return PhotoStorageProviders.Local;
        }

        var trimmed = rawProvider.Trim();
        if (string.Equals(trimmed, PhotoStorageProviders.Local, StringComparison.OrdinalIgnoreCase))
        {
            return PhotoStorageProviders.Local;
        }

        if (string.Equals(trimmed, PhotoStorageProviders.S3, StringComparison.OrdinalIgnoreCase))
        {
            return PhotoStorageProviders.S3;
        }

        if (string.Equals(trimmed, PhotoStorageProviders.AzureBlob, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(trimmed, "Azure", StringComparison.OrdinalIgnoreCase))
        {
            return PhotoStorageProviders.AzureBlob;
        }

        throw new InvalidOperationException(
            $"PhotoStorage:Provider '{trimmed}' is not supported. Allowed values: Local, S3, AzureBlob.");
    }

    public static int NormalizeExpiryMinutes(int configuredMinutes, string settingName)
    {
        if (configuredMinutes < 1 || configuredMinutes > PhotoStorageOptions.MaxAllowedPresignedUrlExpiryMinutes)
        {
            throw new InvalidOperationException(
                $"{settingName} must be between 1 and {PhotoStorageOptions.MaxAllowedPresignedUrlExpiryMinutes} minutes.");
        }

        return configuredMinutes;
    }

    public static void Validate(
        PhotoStorageOptions photoOptions,
        LocalStorageOptions localOptions,
        S3StorageOptions s3Options,
        AzureStorageOptions azureOptions,
        bool allowInsecureHttpEndpoints = false,
        bool requireDedicatedSigningKey = false,
        string? jwtSigningKey = null)
    {
        ArgumentNullException.ThrowIfNull(photoOptions);
        ArgumentNullException.ThrowIfNull(localOptions);
        ArgumentNullException.ThrowIfNull(s3Options);
        ArgumentNullException.ThrowIfNull(azureOptions);

        var provider = NormalizeProvider(photoOptions.Provider);
        NormalizeExpiryMinutes(photoOptions.PresignedUrlExpiryMinutes, "PhotoStorage:PresignedUrlExpiryMinutes");
        ValidateSigningKey(photoOptions.SigningKey, requireDedicatedSigningKey, jwtSigningKey);

        switch (provider)
        {
            case PhotoStorageProviders.Local:
                ValidateLocal(photoOptions, localOptions);
                break;

            case PhotoStorageProviders.S3:
                ValidateS3(s3Options, allowInsecureHttpEndpoints);
                break;

            case PhotoStorageProviders.AzureBlob:
                ValidateAzure(azureOptions, allowInsecureHttpEndpoints);
                break;
        }
    }

    private static void ValidateSigningKey(
        string? signingKey,
        bool requireDedicatedSigningKey,
        string? jwtSigningKey)
    {
        if (string.IsNullOrWhiteSpace(signingKey))
        {
            if (requireDedicatedSigningKey)
            {
                throw new InvalidOperationException(
                    "PhotoStorage:SigningKey is required in non-development environments and must be at least 32 bytes long.");
            }

            return;
        }

        if (System.Text.Encoding.UTF8.GetByteCount(signingKey) < 32)
        {
            throw new InvalidOperationException("PhotoStorage:SigningKey must be at least 32 bytes long.");
        }

        if (!string.IsNullOrWhiteSpace(jwtSigningKey) &&
            string.Equals(signingKey, jwtSigningKey, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "PhotoStorage:SigningKey must be a dedicated secret separate from Jwt:Key.");
        }
    }

    private static void ValidateLocal(PhotoStorageOptions photoOptions, LocalStorageOptions localOptions)
    {
        if (string.IsNullOrWhiteSpace(localOptions.RootPath))
        {
            return;
        }

        string fullRoot;
        try
        {
            fullRoot = System.IO.Path.GetFullPath(localOptions.RootPath.Trim());
        }
        catch (Exception)
        {
            throw new InvalidOperationException("LocalStorage:RootPath is not a valid filesystem path.");
        }

        if (!string.IsNullOrWhiteSpace(photoOptions.WebRootPath))
        {
            var fullWebRoot = System.IO.Path.GetFullPath(photoOptions.WebRootPath.Trim())
                .TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            var normalizedRoot = fullRoot.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);

            if (string.Equals(normalizedRoot, fullWebRoot, StringComparison.OrdinalIgnoreCase) ||
                normalizedRoot.StartsWith(fullWebRoot + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "LocalStorage:RootPath must reside outside the public web root (wwwroot).");
            }
        }
    }

    private static void ValidateS3(S3StorageOptions s3Options, bool allowInsecureHttpEndpoints)
    {
        if (string.IsNullOrWhiteSpace(s3Options.BucketName))
        {
            throw new InvalidOperationException("S3Storage:BucketName is required when PhotoStorage:Provider is S3.");
        }

        if (string.IsNullOrWhiteSpace(s3Options.Region))
        {
            throw new InvalidOperationException("S3Storage:Region is required when PhotoStorage:Provider is S3.");
        }

        NormalizeExpiryMinutes(s3Options.PresignedUrlExpiryMinutes, "S3Storage:PresignedUrlExpiryMinutes");

        var hasServiceUrl = !string.IsNullOrWhiteSpace(s3Options.ServiceUrl);
        if (hasServiceUrl)
        {
            if (!Uri.TryCreate(s3Options.ServiceUrl.Trim(), UriKind.Absolute, out var serviceUri))
            {
                throw new InvalidOperationException("S3Storage:ServiceUrl must be a valid absolute URL.");
            }

            if (!string.Equals(serviceUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
                !(allowInsecureHttpEndpoints && serviceUri.IsLoopback && string.Equals(serviceUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("S3Storage:ServiceUrl must use HTTPS.");
            }
        }

        var hasAccessKey = !string.IsNullOrWhiteSpace(s3Options.AccessKey);
        var hasSecretKey = !string.IsNullOrWhiteSpace(s3Options.SecretKey);

        if (hasAccessKey != hasSecretKey)
        {
            throw new InvalidOperationException(
                "Both S3Storage:AccessKey and S3Storage:SecretKey must be configured together.");
        }

        if (!hasAccessKey && !s3Options.UseIamRole)
        {
            throw new InvalidOperationException(
                "S3Storage requires S3Storage:AccessKey and S3Storage:SecretKey, or S3Storage:UseIamRole=true for AWS IAM role authentication.");
        }

        if (!hasAccessKey && hasServiceUrl && s3Options.UseIamRole)
        {
            // Custom S3-compatible providers like DigitalOcean Spaces require static AccessKey/SecretKey credentials
            var uri = new Uri(s3Options.ServiceUrl.Trim());
            if (!uri.Host.EndsWith(".amazonaws.com", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "Custom S3-compatible endpoints require S3Storage:AccessKey and S3Storage:SecretKey.");
            }
        }
    }

    private static void ValidateAzure(AzureStorageOptions azureOptions, bool allowInsecureHttpEndpoints)
    {
        if (string.IsNullOrWhiteSpace(azureOptions.ContainerName))
        {
            throw new InvalidOperationException("AzureStorage:ContainerName is required when PhotoStorage:Provider is AzureBlob.");
        }

        NormalizeExpiryMinutes(azureOptions.PresignedUrlExpiryMinutes, "AzureStorage:PresignedUrlExpiryMinutes");

        var hasConnectionString = !string.IsNullOrWhiteSpace(azureOptions.ConnectionString);
        var hasServiceUri = !string.IsNullOrWhiteSpace(azureOptions.ServiceUri);

        if (hasServiceUri)
        {
            if (!Uri.TryCreate(azureOptions.ServiceUri.Trim(), UriKind.Absolute, out var serviceUri))
            {
                throw new InvalidOperationException("AzureStorage:ServiceUri must be a valid absolute URL.");
            }

            if (!string.Equals(serviceUri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) &&
                !(allowInsecureHttpEndpoints && serviceUri.IsLoopback && string.Equals(serviceUri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidOperationException("AzureStorage:ServiceUri must use HTTPS.");
            }
        }

        if (!hasConnectionString && !(azureOptions.UseManagedIdentity && hasServiceUri))
        {
            throw new InvalidOperationException(
                "AzureStorage requires either AzureStorage:ConnectionString or AzureStorage:ServiceUri with AzureStorage:UseManagedIdentity=true.");
        }
    }
}
