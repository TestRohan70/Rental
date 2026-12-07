
namespace Premisus.Domain.Entities;

public class PmSocietyWingFlatConfig
{
    public int Id { get; set; }

    public int SocietyId { get; set; }

    public int WingId { get; set; }

    public int FloorId { get; set; }

    public int FlatTypeId { get; set; }

    public int FlatID { get; set; }

    public string? FlatNumber { get; set; }

    public bool IsActive { get; set; } = true;

    public virtual PmAccount Society { get; set; } = null!;

    public virtual WingMaster Wing { get; set; } = null!;

    public virtual FloorMaster Floor { get; set; } = null!;

    public virtual FlatCategoryMaster FlatType { get; set; } = null!;

    public virtual PmFlatConfig? Flat { get; set; }
}
