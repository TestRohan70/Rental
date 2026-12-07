using System;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace Premisus.Application.Features.SocietyManagement.DTOs;

public class PmAccountSaveDto
{
    [Required]
    [MaxLength(200)]
    public string SocName { get; set; } = string.Empty;

    [MaxLength(50)]
    public string? Code { get; set; }

    [EmailAddress]
    [MaxLength(255)]
    public string? Email { get; set; }

    [MaxLength(20)]
    public string? Phone { get; set; }

    public bool IsActive { get; set; } = true;

    public JsonDocument? SpcDtl { get; set; }
}

public class PmAccountResponseDto
{
    public int ID { get; set; }
    public string? SocName { get; set; }
    public string? Code { get; set; }
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public bool IsActive { get; set; }
    public JsonDocument? SpcDtl { get; set; }
    public DateTime? CreatedDate { get; set; }
    public DateTime? ModifiedDate { get; set; }
}
