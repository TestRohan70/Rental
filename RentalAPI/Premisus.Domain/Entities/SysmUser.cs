using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Premisus.Domain.Entities;

public partial class SysmUser
{
    public int Id { get; set; }

    public string? UserName { get; set; }

    public string? Email { get; set; }

    [JsonIgnore]
    public string? Password { get; set; }

    // Legacy string column in DB, not used for authorization
    public string? Role { get; set; }

    public int? RoleId { get; set; }
    public int? AdminID { get; set; }
    public bool IsActive { get; set; } = true;

    public DateTime CreatedDate { get; set; } = DateTime.UtcNow;

    public DateTime? UpdatedDate { get; set; }

    [JsonIgnore]
    public virtual Role? RoleNavigation { get; set; }

    [JsonIgnore]
    public virtual Resident? Resident { get; set; }

    [JsonIgnore]
    public virtual ICollection<SocietyUserMapping> SocietyUserMappings { get; set; } = new List<SocietyUserMapping>();

    [JsonIgnore]
    public virtual ICollection<Notification> Notifications { get; set; } = new List<Notification>();
}
