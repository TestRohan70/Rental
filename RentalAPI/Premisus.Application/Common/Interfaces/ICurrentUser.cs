namespace Premisus.Application.Common.Interfaces;

public interface ICurrentUser
{
    int? UserId { get; }
    string? UserName { get; }
    string? Email { get; }
    string? Role { get; }
    int? RoleId { get; }
    bool IsAuthenticated { get; }

    int GetRequiredUserId();
}
