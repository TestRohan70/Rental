using System;
using System.IO;
using System.Threading.Tasks;

namespace Premisus.Application.Common.Models;

/// <summary>
/// Provider-neutral upload request for visitor photos partitioned by society and UTC upload month.
/// </summary>
public sealed record PhotoUploadRequest(
    FileUploadPayload File,
    int SocietyId,
    DateTimeOffset? UploadedAtUtc = null);

/// <summary>
/// Provider-neutral metadata returned after persisting a visitor photo.
/// </summary>
public sealed record PhotoUploadResult(
    string ObjectKey,
    string ContentType,
    long SizeBytes);

/// <summary>
/// Readable stream and MIME content type returned by photo storage providers.
/// </summary>
public sealed record PhotoReadResult(
    Stream Stream,
    string ContentType) : IDisposable, IAsyncDisposable
{
    public void Dispose() => Stream.Dispose();

    public ValueTask DisposeAsync() => Stream.DisposeAsync();
}
