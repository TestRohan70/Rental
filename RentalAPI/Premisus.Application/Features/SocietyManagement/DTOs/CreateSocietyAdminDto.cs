using System.ComponentModel.DataAnnotations;

namespace Premisus.Application.Features.SocietyManagement.DTOs;

public class CreateSocietyAdminRequestDto
{
    [Required]
    public string UserName { get; set; } = null!;

    [Required]
    [EmailAddress]
    public string Email { get; set; } = null!;

    [Required]
    [MinLength(6, ErrorMessage = "Password must be at least 6 characters long.")]
    [MaxLength(128, ErrorMessage = "Password cannot exceed 128 characters.")]
    public string Password { get; set; } = null!;
}

public class CreateSocietyAdminDto : CreateSocietyAdminRequestDto
{
    public int SocietyId { get; set; }
}
