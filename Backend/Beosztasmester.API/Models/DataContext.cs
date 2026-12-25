using Microsoft.EntityFrameworkCore;
using Beosztasmester.Models.Data;
using System.Linq.Expressions;

namespace Beosztasmester.Models;

public class DataContext : DbContext
{
    public DbSet<Assignment> Assignments { get; set; }
    public DbSet<AuditEntry> AuditEntries { get; set; }
    public DbSet<Competency> Competencies { get; set; }
    public DbSet<DemandTemplate> DemandTemplates { get; set; }
    public DbSet<Demand> Demands { get; set; }
    public DbSet<Employee> Employees { get; set; }
    public DbSet<EmployeeCompetency> EmployeeCompetencies { get; set; }
    public DbSet<Horizon> Horizons { get; set; }
    public DbSet<Department> Department { get; set; }
    public DbSet<Request> Requests { get; set; }
    public DbSet<RosterVersion> RosterVersions { get; set; }
    public DbSet<Rule> Rules { get; set; }
    public DbSet<ShiftType> ShiftTypes { get; set; }
    public DbSet<Unavailability> Unavailabilities { get; set; }
    public DbSet<SolverRun> SolverRuns { get; set; }

    public DataContext(DbContextOptions<DataContext> options) : base(options)
    {
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Competency>()
            .HasIndex(competency => competency.Code)
            .IsUnique();

        modelBuilder.Entity<SolverRun>()
            .Property(run => run.TimeLimitSec)
            .HasDefaultValue(300);

        modelBuilder.Entity<RosterVersion>()
            .Property(version => version.Source)
            .HasDefaultValue("manual");

        modelBuilder.Entity<RosterVersion>()
            .HasIndex(version => new { version.HorizonId, version.Status })
            .HasDatabaseName("IX_RosterVersions_HorizonId_Status");

        modelBuilder.Entity<Assignment>()
            .HasIndex(assignment => assignment.RosterVersionId)
            .HasDatabaseName("IX_Assignments_RosterVersionId");

        modelBuilder.Entity<Assignment>()
            .HasIndex(assignment => new { assignment.EmployeeId, assignment.Date })
            .HasDatabaseName("IX_Assignments_EmployeeId_Date");

        // One active assignment per cell (version, employee, date). The filtered
        // unique index keeps soft-deleted history rows while enforcing the H2 shape.
        modelBuilder.Entity<Assignment>()
            .HasIndex(assignment => new
            {
                assignment.RosterVersionId,
                assignment.EmployeeId,
                assignment.Date
            })
            .IsUnique()
            .HasFilter("\"DeletedAtUtc\" IS NULL")
            .HasDatabaseName("IX_Assignments_RosterVersionId_EmployeeId_Date");

        modelBuilder.Entity<AuditEntry>()
            .HasIndex(entry => new { entry.Entity, entry.EntityId })
            .HasDatabaseName("IX_AuditEntries_Entity_EntityId");

        modelBuilder.Entity<AuditEntry>()
            .HasIndex(entry => entry.Timestamp)
            .HasDatabaseName("IX_AuditEntries_Timestamp");

        foreach (var entityType in modelBuilder.Model.GetEntityTypes())
        {
            if (typeof(ISoftDeletable).IsAssignableFrom(entityType.ClrType))
            {
                var parameter = Expression.Parameter(entityType.ClrType, "entity");
                var deletedAt = Expression.Property(parameter, nameof(ISoftDeletable.DeletedAtUtc));
                var filter = Expression.Lambda(
                    Expression.Equal(deletedAt, Expression.Constant(null, typeof(DateTime?))),
                    parameter);
                modelBuilder.Entity(entityType.ClrType).HasQueryFilter(filter);
            }

            var idProperty = entityType.FindProperty("Id");
            if (idProperty?.ClrType == typeof(Guid) &&
                entityType.FindPrimaryKey()?.Properties.SingleOrDefault() == idProperty)
            {
                modelBuilder.Entity(entityType.ClrType)
                    .Property<Guid>("Id")
                    .HasDefaultValueSql("gen_random_uuid()");
            }
        }
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        ConvertDeletesToSoftDeletes();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        ConvertDeletesToSoftDeletes();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void ConvertDeletesToSoftDeletes()
    {
        ChangeTracker.DetectChanges();
        var deletedEntries = ChangeTracker.Entries<ISoftDeletable>()
            .Where(entry => entry.State == EntityState.Deleted)
            .ToArray();

        foreach (var entry in deletedEntries)
        {
            entry.State = EntityState.Modified;
            entry.Entity.DeletedAtUtc = DateTime.UtcNow;
        }
    }
}


/*
 * Claude fordítások
 * -----------------
 * Szervezeti_egység    -   Organizational_Unit
 * Dolgozó	            -   Employee
 * Kompetencia	        -   Competency
 * Dolgozó_kompetencia	-   EmployeeCompetency
 * Műszaktípus	        -   ShiftType
 * Elérhetetlenség	    -   Unavailability
 * Kérés	            -   Request
 * Igény_sablon	        -   DemandTemplate
 * Igény	            -   Demand
 * Szabály	            -   Rule
 * Horizont	            -   Horizon
 * Beosztás_verzió	    -   RosterVersion
 * Hozzárendelés	    -   Assignment
 * Solver_futás	        -   SolverRun
 * Auditbejegyzés	    -   AuditEntry
 */
