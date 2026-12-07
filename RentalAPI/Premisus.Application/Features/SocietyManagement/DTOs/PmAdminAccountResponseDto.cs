using System;

namespace Premisus.Application.Features.SocietyManagement.DTOs;

public class PmAdminAccountResponseDto
{
    public int ID { get; set; }
    public int SocietyID { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string? Phone { get; set; }
    public string Username { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTime CreatedDate { get; set; }
}
