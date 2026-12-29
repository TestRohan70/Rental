using Microsoft.Extensions.Options;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Infrastructure.Options;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Infrastructure.Storage;

public sealed class VisitorPhotoStorageService : IPhotoStorageService
{
    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp"
    };

    private const long MaxFileSizeBytes = 5 * 1024 * 1024;

    private readonly PhotoStorageOptions _options;

    public VisitorPhotoStorageService(IOptions<PhotoStorageOptions> options)
    {
        _options = options?.Value ?? new PhotoStorageOptions();
    }

    public async Task<string?> SaveAsync(FileUploadPayload? file, CancellationToken cancellationToken = default)
    {
        if (file is null)
        {
            return null;
        }

        if (file.Length <= 0)
        {
            throw new InvalidOperationException("Visitor photo must not be empty.");
        }

        if (file.Length > MaxFileSizeBytes)
        {
            throw new InvalidOperationException("Visitor photo must be 5 MB or smaller.");
        }

        var extension = Path.GetExtension(file.FileName);
        if (string.IsNullOrWhiteSpace(extension) || !AllowedExtensions.Contains(extension))
        {
            throw new InvalidOperationException("Only JPG, PNG, or WEBP images are allowed.");
        }

        Stream sourceStream = file.Content;
        MemoryStream? bufferedStream = null;
        if (!sourceStream.CanSeek)
        {
            bufferedStream = new MemoryStream();
            await sourceStream.CopyToAsync(bufferedStream, cancellationToken);
            bufferedStream.Position = 0;
            sourceStream = bufferedStream;
        }

        try
        {
            if (!await IsValidImageSignatureAsync(sourceStream, extension, cancellationToken))
            {
                throw new InvalidOperationException("Uploaded file content does not match a valid JPG, PNG, or WEBP image.");
            }

            sourceStream.Position = 0;

            // Store visitor photos outside wwwroot so anonymous static middleware cannot serve them
            var privateFolder = GetPrivateUploadsRoot();
            Directory.CreateDirectory(privateFolder);

            var fileName = $"{Guid.NewGuid():N}{extension.ToLowerInvariant()}";
            var physicalPath = ResolveSafePath(privateFolder, fileName)
                ?? throw new InvalidOperationException("Invalid target path for visitor photo.");

            await using var stream = new FileStream(physicalPath, FileMode.CreateNew);
            await sourceStream.CopyToAsync(stream, cancellationToken);

            return $"/uploads/visitors/{fileName}";
        }
        finally
        {
            if (bufferedStream != null)
            {
                await bufferedStream.DisposeAsync();
            }
        }
    }

    public (Stream Stream, string ContentType)? OpenRead(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var safeName = Path.GetFileName(fileName);
        if (!string.Equals(safeName, fileName, StringComparison.Ordinal))
        {
            return null;
        }

        var extension = Path.GetExtension(safeName);
        if (!AllowedExtensions.Contains(extension))
        {
            return null;
        }

        var privatePath = ResolveSafePath(GetPrivateUploadsRoot(), safeName);
        if (privatePath != null && File.Exists(privatePath))
        {
            return (File.OpenRead(privatePath), GetContentType(extension));
        }

        // Read-only fallback for legacy photos already saved under wwwroot/uploads/visitors
        if (!string.IsNullOrWhiteSpace(_options.WebRootPath))
        {
            var legacyRoot = Path.Combine(_options.WebRootPath, "uploads", "visitors");
            var legacyPath = ResolveSafePath(legacyRoot, safeName);
            if (legacyPath != null && File.Exists(legacyPath))
            {
                return (File.OpenRead(legacyPath), GetContentType(extension));
            }
        }

        return null;
    }

    public Task DeleteAsync(string? storedPath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(storedPath))
        {
            return Task.CompletedTask;
        }

        var pathWithoutQuery = storedPath.Split('?')[0];
        var safeName = Path.GetFileName(pathWithoutQuery);
        if (string.IsNullOrWhiteSpace(safeName))
        {
            return Task.CompletedTask;
        }

        var extension = Path.GetExtension(safeName);
        if (!AllowedExtensions.Contains(extension))
        {
            return Task.CompletedTask;
        }

        var privatePath = ResolveSafePath(GetPrivateUploadsRoot(), safeName);
        if (privatePath != null && File.Exists(privatePath))
        {
            File.Delete(privatePath);
        }

        return Task.CompletedTask;
    }

    private string GetPrivateUploadsRoot()
    {
        var contentRoot = string.IsNullOrWhiteSpace(_options.ContentRootPath)
            ? AppContext.BaseDirectory
            : _options.ContentRootPath;
        return Path.Combine(contentRoot, "App_Data", "uploads", "visitors");
    }

    private static string? ResolveSafePath(string rootDir, string safeFileName)
    {
        var fullRoot = Path.GetFullPath(rootDir);
        var combined = Path.GetFullPath(Path.Combine(fullRoot, safeFileName));
        return combined.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? combined
            : null;
    }

    private static string GetContentType(string extension) => extension.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "application/octet-stream"
    };

    private static async Task<bool> IsValidImageSignatureAsync(Stream stream, string extension, CancellationToken cancellationToken)
    {
        var header = new byte[12];
        var read = await stream.ReadAsync(header.AsMemory(0, header.Length), cancellationToken);
        if (read < 4)
        {
            return false;
        }

        var ext = extension.ToLowerInvariant();
        if (ext is ".jpg" or ".jpeg")
        {
            return header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF;
        }

        if (ext == ".png")
        {
            return read >= 8 &&
                   header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47 &&
                   header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A;
        }

        if (ext == ".webp")
        {
            return read >= 12 &&
                   header[0] == (byte)'R' && header[1] == (byte)'I' && header[2] == (byte)'F' && header[3] == (byte)'F' &&
                   header[8] == (byte)'W' && header[9] == (byte)'E' && header[10] == (byte)'B' && header[11] == (byte)'P';
        }

        return false;
    }
}
