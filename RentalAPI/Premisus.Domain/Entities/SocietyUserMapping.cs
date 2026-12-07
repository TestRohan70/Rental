using System;
using System.Text.Json.Serialization;

namespace Premisus.Domain.Entities;

public class SocietyUserMapping
{
    public int Id { get; set; }

    public int SocietyId { get; set; }

    public int UserId { get; set; }

    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

    public bool IsActive { get; set; } = true;

    [JsonIgnore]
    public virtual SocietyMaster Society { get; set; } = null!;

    [JsonIgnore]
    public virtual SysmUser User { get; set; } = null!;
}
