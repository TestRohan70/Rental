using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace Premisus.Application.Features.ResidentManagement.DTOs
{
    public class CreateResidentDto
    {
        [Required]
        public string Name { get; set; } = string.Empty;

        [Required]
        [EmailAddress]
        public string Email { get; set; } = string.Empty;

        public string Wing { get; set; } = string.Empty;

        public int FlatNo { get; set; }

        [Required]
        [JsonPropertyName("role")]
        public string Role { get; set; } = string.Empty;

        [Required]
        [MinLength(6, ErrorMessage = "Password must be at least 6 characters long.")]
        [MaxLength(128, ErrorMessage = "Password cannot exceed 128 characters.")]
        public string Password { get; set; } = string.Empty;

        public int? SocietyId { get; set; }

        public int? SocietyWingFlatConfigId { get; set; }
    }
}
