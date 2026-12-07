namespace Premisus.Application.Features.VisitorManagement.DTOs;

public sealed class ResidentLookupResponseDto
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Wing { get; set; }
    public string FlatNo { get; set; } = string.Empty;
    public int SocietyWingFlatConfigId { get; set; }
    public string? OwnershipType { get; set; }
}
