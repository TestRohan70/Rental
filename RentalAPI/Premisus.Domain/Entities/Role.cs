using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Premisus.Domain.Entities;

public class Role
{
    public int Id { get; set; }

    public string Code { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;

    [JsonIgnore]
    public virtual ICollection<SysmUser> Users { get; set; } = new List<SysmUser>();
}
