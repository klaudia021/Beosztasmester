using System.ComponentModel.DataAnnotations;

namespace Beosztasmester.Models.Data
{
    public class Competency : ISoftDeletable

    {
        [Key]
        public Guid Id { get; set; }
        public DateTime? DeletedAtUtc { get; set; }

        [Required]
        [StringLength(50)]
        public string Code { get; set; } = string.Empty;

        [Required]
        [StringLength(200)]
        public string Name { get; set; } = string.Empty;

        public ICollection<EmployeeCompetency> EmployeeCompetencies { get; set; } = new List<EmployeeCompetency>();
    }
}
