namespace Premisus.Application.Features.SecurityManagement.DTOs;

public class CreateSecurityUserDto
{
    public string Name { get; set; } = null!;

    public string Email { get; set; } = null!;

    public string Password { get; set; } = null!;
}
