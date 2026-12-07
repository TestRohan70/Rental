using System;

namespace Premisus.Application.Features.SecurityManagement.DTOs;

public class GateStaffResponseDto
{
    public int Id { get; set; }
    public string? UserName { get; set; }
    public string? Email { get; set; }
    public string Role { get; set; } = "Security";
    public bool IsActive { get; set; }
    public DateTime CreatedDate { get; set; }
}
