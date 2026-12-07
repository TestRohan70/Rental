
namespace Premisus.Domain.Entities;

public class SocietyMaster
{
    public int Id { get; set; }

    public string Code { get; set; } = null!;

    public string Name { get; set; } = null!;

    public string? Location { get; set; }
}
