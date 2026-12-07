using Microsoft.AspNetCore.Http;

namespace RentalAPI.Contracts.Visitor;

public class CreateUnplannedVisitorFormDto
{
    public string VisitorName { get; set; } = null!;

    public string? VisitorPhone { get; set; }

    public string? Purpose { get; set; }

    public int SocietyWingFlatConfigId { get; set; }

    public IFormFile? VisitorPhoto { get; set; }
}
