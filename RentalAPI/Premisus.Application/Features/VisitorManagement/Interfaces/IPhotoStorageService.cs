using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Premisus.Application.Common.Models;

namespace Premisus.Application.Features.VisitorManagement.Interfaces;

public interface IPhotoStorageService
{
    Task<string?> SaveAsync(FileUploadPayload? file, CancellationToken cancellationToken = default);
    (Stream Stream, string ContentType)? OpenRead(string fileName);
    Task DeleteAsync(string? storedPath, CancellationToken cancellationToken = default);
}
