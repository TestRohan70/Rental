using Premisus.Application.Common.Models;
using Premisus.Application.Features.VisitorManagement.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Infrastructure.Storage;

internal sealed class ValidatedPhotoUpload : IAsyncDisposable
{
    private readonly MemoryStream? _ownedBufferedStream;

    public ValidatedPhotoUpload(
        string objectKey,
        string normalizedExtension,
        string contentType,
        long sizeBytes,
        Stream uploadStream,
        MemoryStream? ownedBufferedStream)
    {
        ObjectKey = objectKey;
        NormalizedExtension = normalizedExtension;
        ContentType = contentType;
        SizeBytes = sizeBytes;
        UploadStream = uploadStream;
        _ownedBufferedStream = ownedBufferedStream;
    }

    public string ObjectKey { get; }
    public string NormalizedExtension { get; }
    public string ContentType { get; }
    public long SizeBytes { get; }
    public Stream UploadStream { get; }

    public async ValueTask DisposeAsync()
    {
        if (_ownedBufferedStream is not null)
        {
            await _ownedBufferedStream.DisposeAsync();
        }
    }
}

internal static class PhotoUploadValidator
{
    public const int MaxFileSizeBytes = 5 * 1024 * 1024;

    private static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".webp"
    };

    public static bool IsAllowedExtension(string? extension) =>
        !string.IsNullOrWhiteSpace(extension) && AllowedExtensions.Contains(extension);

    public static string GetContentType(string extension) => extension.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".webp" => "image/webp",
        _ => "application/octet-stream"
    };

    public static async Task<ValidatedPhotoUpload> ValidateAndPrepareAsync(
        PhotoUploadRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.File);

        if (request.SocietyId <= 0)
        {
            throw new InvalidOperationException("A valid positive SocietyId is required to store visitor photos.");
        }

        var file = request.File;
        if (file.Length <= 0)
        {
            throw new InvalidOperationException("Visitor photo must not be empty.");
        }

        if (file.Length > MaxFileSizeBytes)
        {
            throw new InvalidOperationException("Visitor photo must be 5 MB or smaller.");
        }

        var extension = Path.GetExtension(file.FileName);
        if (!IsAllowedExtension(extension))
        {
            throw new InvalidOperationException("Only JPG, PNG, or WEBP images are allowed.");
        }

        var normalizedExt = extension!.ToLowerInvariant();
        var sourceStream = file.Content;
        MemoryStream? ownedBuffer = null;

        try
        {
            long verifiedSize;
            if (!sourceStream.CanSeek)
            {
                ownedBuffer = await CopyWithSizeCapAsync(sourceStream, MaxFileSizeBytes, cancellationToken);
                verifiedSize = ownedBuffer.Length;
                sourceStream = ownedBuffer;
            }
            else
            {
                verifiedSize = sourceStream.Length;
                if (verifiedSize <= 0)
                {
                    throw new InvalidOperationException("Visitor photo must not be empty.");
                }

                if (verifiedSize > MaxFileSizeBytes)
                {
                    throw new InvalidOperationException("Visitor photo must be 5 MB or smaller.");
                }

                sourceStream.Position = 0;
            }

            if (!await MatchesMagicBytesAsync(sourceStream, normalizedExt, cancellationToken))
            {
                throw new InvalidOperationException("Uploaded file content does not match a valid JPG, PNG, or WEBP image.");
            }

            sourceStream.Position = 0;

            var objectKey = VisitorPhotoReference.BuildObjectKey(
                request.SocietyId,
                request.UploadedAtUtc ?? DateTimeOffset.UtcNow,
                Guid.NewGuid(),
                normalizedExt);

            var result = new ValidatedPhotoUpload(
                objectKey,
                normalizedExt,
                GetContentType(normalizedExt),
                verifiedSize,
                sourceStream,
                ownedBuffer);

            ownedBuffer = null;
            return result;
        }
        catch
        {
            if (ownedBuffer is not null)
            {
                await ownedBuffer.DisposeAsync();
            }

            throw;
        }
    }

    private static async Task<MemoryStream> CopyWithSizeCapAsync(
        Stream source,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        var buffer = new byte[81920];
        var ms = new MemoryStream();
        try
        {
            long total = 0;
            int read;
            while ((read = await source.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
            {
                total += read;
                if (total > maxBytes)
                {
                    throw new InvalidOperationException("Visitor photo must be 5 MB or smaller.");
                }

                await ms.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }

            if (total <= 0)
            {
                throw new InvalidOperationException("Visitor photo must not be empty.");
            }

            ms.Position = 0;
            return ms;
        }
        catch
        {
            await ms.DisposeAsync();
            throw;
        }
    }

    private static async Task<bool> MatchesMagicBytesAsync(
        Stream stream,
        string normalizedExtension,
        CancellationToken cancellationToken)
    {
        var header = new byte[12];
        var offset = 0;
        while (offset < header.Length)
        {
            var bytesRead = await stream.ReadAsync(header.AsMemory(offset, header.Length - offset), cancellationToken);
            if (bytesRead == 0)
            {
                break;
            }
            offset += bytesRead;
        }

        if (offset < 4)
        {
            return false;
        }

        return normalizedExtension switch
        {
            ".jpg" or ".jpeg" => header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF,
            ".png" => offset >= 8 &&
                      header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47 &&
                      header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A,
            ".webp" => offset >= 12 &&
                       header[0] == (byte)'R' && header[1] == (byte)'I' && header[2] == (byte)'F' && header[3] == (byte)'F' &&
                       header[8] == (byte)'W' && header[9] == (byte)'E' && header[10] == (byte)'B' && header[11] == (byte)'P',
            _ => false
        };
    }
}
