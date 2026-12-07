using System;
using System.Text.Json.Serialization;

namespace Premisus.Domain.Entities;

public class ResidentFlatMapping
{
    public int Id { get; set; }

    public int ResidentId { get; set; }

    public int SocietyWingFlatConfigId { get; set; }

    public string? OwnershipType { get; set; }

    public bool IsPrimary { get; set; } = true;

    public DateTime StartDate { get; set; } = DateTime.UtcNow;

    public DateTime? EndDate { get; set; }

    public bool IsActive { get; set; } = true;

    [JsonIgnore]
    public virtual Resident Resident { get; set; } = null!;

    [JsonIgnore]
    public virtual PmSocietyWingFlatConfig SocietyWingFlatConfig { get; set; } = null!;
}
