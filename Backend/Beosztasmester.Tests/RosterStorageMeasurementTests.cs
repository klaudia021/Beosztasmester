using Beosztasmester.Models;
using Beosztasmester.Models.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;
using Xunit.Abstractions;

namespace Beosztasmester.Tests;

public sealed class RosterStorageMeasurementTests
{
    private readonly ITestOutputHelper _output;

    public RosterStorageMeasurementTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public void AssignmentTableHasRequiredSnapshotIndexes()
    {
        var options = new DbContextOptionsBuilder<DataContext>()
            .UseInMemoryDatabase($"storage-index-test-{Guid.NewGuid():N}")
            .Options;
        using var db = new DataContext(options);

        var entity = db.Model.FindEntityType(typeof(Assignment));
        Assert.NotNull(entity);
        var indexes = entity!.GetIndexes().ToList();
        bool HasIndex(params string[] properties) => indexes.Any(index =>
            index.Properties.Select(property => property.Name).SequenceEqual(properties));

        Assert.True(HasIndex("RosterVersionId"));
        Assert.True(HasIndex("EmployeeId", "Date"));
        var uniqueCellIndex = Assert.Single(indexes, index =>
            index.Properties.Select(property => property.Name).SequenceEqual(
                new[] { "RosterVersionId", "EmployeeId", "Date" }));
        Assert.True(uniqueCellIndex.IsUnique);

        var auditEntity = db.Model.FindEntityType(typeof(AuditEntry));
        Assert.NotNull(auditEntity);
        Assert.Contains(auditEntity!.GetIndexes(), index =>
            index.Properties.Select(property => property.Name)
                .SequenceEqual(new[] { "Entity", "EntityId" }));
    }

    [Fact]
    public void ReportsLSizeTwentyVersionStorageProjection()
    {
        const int employees = 120;
        const int days = 28;
        const int versions = 20;
        const int cellsPerVersion = employees * days;
        const int denseRows = cellsPerVersion * versions;

        _output.WriteLine(
            "L-size (120 employees x 28 days) with {0} snapshot versions: " +
            "{1} cells/version, {2} dense Assignment rows worst-case.",
            versions,
            cellsPerVersion,
            denseRows);
        _output.WriteLine(
            "Run Backend/scripts/measure_roster_storage.sql against PostgreSQL for " +
            "pg_total_relation_size and EXPLAIN results.");

        Assert.Equal(3360, cellsPerVersion);
        Assert.Equal(67200, denseRows);
    }
}
