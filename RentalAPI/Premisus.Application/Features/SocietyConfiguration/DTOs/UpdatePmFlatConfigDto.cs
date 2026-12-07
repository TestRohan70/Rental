using System.ComponentModel.DataAnnotations;

namespace Premisus.Application.Features.SocietyConfiguration.DTOs
{
    public class UpdatePmFlatConfigDto
    {
        [Required]
        [MaxLength(50)]
        public string FlatNumber { get; set; } = string.Empty;

        [Required]
        public int FlatTypeID { get; set; }

        public bool IsActive { get; set; }
    }
}
