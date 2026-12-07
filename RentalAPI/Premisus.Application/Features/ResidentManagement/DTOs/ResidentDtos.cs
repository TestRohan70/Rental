using System;
using System.ComponentModel.DataAnnotations;

namespace Premisus.Application.Features.ResidentManagement.DTOs;

public class ResidentResponseDto
{
    public int Id { get; set; }
    public int? UserId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Address { get; set; }
    public bool? Parking { get; set; }
    public int? NoofParking { get; set; }
    public string? Status { get; set; }
    public int? ApprovedBy { get; set; }
    public DateTime? CreatedDate { get; set; }
    public DateTime? UpdatedDate { get; set; }
    public string? UserName { get; set; }
    public string? Email { get; set; }
    public int? SocietyId { get; set; }
}

public class UpdateResidentDto
{
    [Required]
    [MaxLength(200)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Address { get; set; }

    public bool? Parking { get; set; }

    [Range(0, 100)]
    public int? NoofParking { get; set; }
}
