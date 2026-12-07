namespace Premisus.Application.Features.Authentication.DTOs;

public sealed record AuthLoginResponseDto(
    string Token,
    int UserId,
    string? UserName,
    string? Email,
    int? RoleId,
    string Role,
    int? SocietyId,
    int? ResidentId);
