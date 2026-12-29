
namespace Premisus.Domain.Entities;

public class FloorMaster
{
    public int Id { get; set; }

    public int? SocietyID { get; set; }

    public int? WingID { get; set; }

    public string? Code { get; set; } = null!;

    public string Name { get; set; } = null!;

    public int FloorNumber { get; set; }

    public bool IsActive { get; set; } = true;
}
