using System;
using System.Text.Json.Serialization;

namespace Premisus.Domain.Entities;

public partial class VisitorVisit
{
    public int Id { get; set; }

    public int VisitorRequestId { get; set; }

    public DateTime? CheckInDateTime { get; set; }

    public DateTime? CheckOutDateTime { get; set; }

    public int? CheckInSecurityUserId { get; set; }

    public int? CheckOutSecurityUserId { get; set; }

    public string? Gate { get; set; }

    public int StatusId { get; set; }

    public DateTime CreatedDate { get; set; }

    [JsonIgnore]
    public virtual VisitorRequest VisitorRequest { get; set; } = null!;

    [JsonIgnore]
    public virtual SysmUser? CheckInSecurityUser { get; set; }

    [JsonIgnore]
    public virtual SysmUser? CheckOutSecurityUser { get; set; }

    [JsonIgnore]
    public virtual VisitorStatus Status { get; set; } = null!;
}
