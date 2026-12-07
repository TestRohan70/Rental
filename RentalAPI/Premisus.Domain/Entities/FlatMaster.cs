
namespace Premisus.Domain.Entities;

public class FlatMaster
{
    public int Id { get; set; }

    public string Code { get; set; } = null!;

    public int? TypeId { get; set; }

    public virtual FlatCategoryMaster? Type { get; set; }
}
