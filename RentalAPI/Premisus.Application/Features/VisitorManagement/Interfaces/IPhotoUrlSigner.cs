namespace Premisus.Application.Features.VisitorManagement.Interfaces;

public interface IPhotoUrlSigner
{
    string? SignPhotoPath(string? storedPath);
    bool ValidateSignedRequest(string fileName, long expiresUnix, string signature);
}
