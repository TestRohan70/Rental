using System.Threading;
using System.Threading.Tasks;
using Premisus.Application.Common.Models;

namespace Premisus.Application.Features.VisitorManagement.Interfaces;

/// <summary>
/// Provider-independent storage contract for private visitor photos (Local filesystem, S3/Spaces, Azure Blob).
/// </summary>
public interface IPhotoStorageService
{
    Task<PhotoUploadResult?> SaveAsync(PhotoUploadRequest? request, CancellationToken cancellationToken = default);
    Task<PhotoReadResult?> OpenReadAsync(string storedKeyOrPath, CancellationToken cancellationToken = default);
    Task<string?> GetReadUrlAsync(string? storedKeyOrPath, CancellationToken cancellationToken = default);
    Task DeleteAsync(string? storedKeyOrPath, CancellationToken cancellationToken = default);
}
