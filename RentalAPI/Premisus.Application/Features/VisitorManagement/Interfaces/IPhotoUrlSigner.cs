namespace Premisus.Application.Features.VisitorManagement.Interfaces;

public interface IPhotoUrlSigner
{
    string? SignPhotoPath(string? storedPath);
    bool ValidateSignedRequest(string photoPathOrFileName, long expiresUnix, string signature);
}
