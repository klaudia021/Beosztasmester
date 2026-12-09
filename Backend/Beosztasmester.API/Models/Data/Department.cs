using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace Beosztasmester.Models.Data
{
    public class Department : ISoftDeletable
    {
        [Key]
        public Guid Id { get; set; }
        public DateTime? DeletedAtUtc { get; set; }

        [Required]
        [StringLength(200)]
        public string Name { get; set; } = string.Empty;

        public Guid? ParentId { get; set; }

        [ForeignKey(nameof(ParentId))]
        public Department? ParentUnit { get; set; }

        public ICollection<Department> ChildUnits { get; set; } = new List<Department>();
        public ICollection<Employee> Employees { get; set; } = new List<Employee>();
    }
}
