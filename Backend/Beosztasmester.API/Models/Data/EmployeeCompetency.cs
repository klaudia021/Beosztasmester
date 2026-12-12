using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Beosztasmester.Models.Data
{
    public class EmployeeCompetency : ISoftDeletable
    {
        [Key]
        public Guid Id { get; set; }
        public DateTime? DeletedAtUtc { get; set; }
        public Guid EmployeeId { get; set; }

        [ForeignKey(nameof(EmployeeId))]
        public Employee Employee { get; set; } = null!;

        public Guid CompetencyId { get; set; }

        [ForeignKey(nameof(CompetencyId))]
        public Competency Competency { get; set; } = null!;

        public DateTime ValidFrom { get; set; }

        public DateTime? ValidTo { get; set; }
    }
}
