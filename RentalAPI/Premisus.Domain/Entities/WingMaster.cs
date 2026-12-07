
namespace Premisus.Domain.Entities;

public class WingMaster
{
    public int Id { get; set; }

    public string Code { get; set; } = null!;

    public string Name { get; set; } = null!;

    public bool IsActive { get; set; } = true;

    public int SocietyID { get; set; } 
}

