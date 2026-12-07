
namespace Premisus.Domain.Entities;

public class PmWingFloorConfig
{
    public int Id { get; set; }

    public int WingId { get; set; }

    public int FloorId { get; set; }

    public virtual WingMaster Wing { get; set; } = null!;

    public virtual FloorMaster Floor { get; set; } = null!;
}
