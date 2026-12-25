using System.Net.Http.Json;
using System.Text.Json;
using Beosztasmester.Models.DTOs;
using Beosztasmester.Models;
using Beosztasmester.Models.Data;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Beosztasmester.Tests;

public sealed class RosterValidationApiTests
{
    [Fact]
    public async Task ValidateRosterReportsConcreteDefaultRuleViolations()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        Guid versionId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DataContext>();
            var unit = new Department { Id = Guid.NewGuid(), Name = "Validation Unit" };
            var employee = new Employee
            {
                Id = Guid.NewGuid(),
                DepartmentId = unit.Id,
                Name = "Night Worker",
                Status = "ACTIVE",
                ContractHoursPerWeek = 40,
                EntryDate = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            };
            var horizon = new Horizon
            {
                Id = Guid.NewGuid(),
                DepartmentId = unit.Id,
                StartDate = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2026, 3, 28, 0, 0, 0, DateTimeKind.Utc)
            };
            var version = new RosterVersion
            {
                Id = Guid.NewGuid(),
                HorizonId = horizon.Id,
                VersionNumber = 1,
                Status = "DRAFT",
                CreatedDate = DateTime.UtcNow
            };
            var day = new ShiftType
            {
                Id = Guid.NewGuid(),
                DepartmentId = unit.Id,
                Code = "D",
                StartTime = TimeSpan.FromHours(8),
                EndTime = TimeSpan.FromHours(16),
                DurationMinutes = 480
            };
            var night = new ShiftType
            {
                Id = Guid.NewGuid(),
                DepartmentId = unit.Id,
                Code = "N",
                StartTime = TimeSpan.FromHours(22),
                EndTime = TimeSpan.FromHours(6),
                DurationMinutes = 480,
                IsNightShift = true
            };
            db.AddRange(unit, employee, horizon, version, day, night);
            db.Assignments.AddRange(
                new Assignment
                {
                    Id = Guid.NewGuid(),
                    RosterVersionId = version.Id,
                    EmployeeId = employee.Id,
                    Date = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
                    ShiftTypeId = day.Id
                },
                new Assignment
                {
                    Id = Guid.NewGuid(),
                    RosterVersionId = version.Id,
                    EmployeeId = employee.Id,
                    Date = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
                    ShiftTypeId = night.Id
                });
            await db.SaveChangesAsync();
            versionId = version.Id;
        }

        using var response = await client.PostAsync($"/api/rosters/{versionId}/validate", content: null);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        var violations = result.GetProperty("violations").EnumerateArray().ToArray();
        var hardViolations = result.GetProperty("hardViolations").EnumerateArray().ToArray();

        Assert.Contains(hardViolations, item => item.GetProperty("ruleTypeCode").GetString() == "H2");
        Assert.Contains(hardViolations, item => item.GetProperty("ruleTypeCode").GetString() == "H3");
        Assert.Contains(violations, item =>
            item.GetProperty("ruleCode").GetString() == "H2" &&
            item.GetProperty("severity").GetString() == "HARD");
        Assert.False(result.GetProperty("isValid").GetBoolean());
    }

    [Fact]
    public async Task ValidateDraftWithoutPublishedVersionDoesNotReportS7Deviation()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        Guid versionId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DataContext>();
            var unit = new Department { Id = Guid.NewGuid(), Name = "Draft Only Unit" };
            var employee = new Employee
            {
                Id = Guid.NewGuid(),
                DepartmentId = unit.Id,
                Name = "Draft Employee",
                Status = "ACTIVE",
                ContractHoursPerWeek = 40,
                EntryDate = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            };
            var horizon = new Horizon
            {
                Id = Guid.NewGuid(),
                DepartmentId = unit.Id,
                StartDate = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2026, 3, 28, 0, 0, 0, DateTimeKind.Utc)
            };
            var version = new RosterVersion
            {
                Id = Guid.NewGuid(),
                HorizonId = horizon.Id,
                VersionNumber = 1,
                Status = "DRAFT",
                CreatedDate = DateTime.UtcNow
            };
            versionId = version.Id;
            var day = new ShiftType
            {
                Id = Guid.NewGuid(),
                DepartmentId = unit.Id,
                Code = "D",
                StartTime = TimeSpan.FromHours(6),
                EndTime = TimeSpan.FromHours(14),
                DurationMinutes = 480
            };
            db.AddRange(unit, employee, horizon, version, day);
            db.Assignments.Add(new Assignment
            {
                Id = Guid.NewGuid(),
                RosterVersionId = version.Id,
                EmployeeId = employee.Id,
                Date = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
                ShiftTypeId = day.Id
            });
            await db.SaveChangesAsync();
        }

        using var response = await client.PostAsync(
            $"/api/rosters/{versionId}/validate",
            content: null);
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.DoesNotContain(result.GetProperty("violations").EnumerateArray(),
            item => item.GetProperty("ruleCode").GetString() == "S7");
        Assert.DoesNotContain(result.GetProperty("softViolations").EnumerateArray(),
            item => item.GetProperty("ruleCode").GetString() == "S7");
    }

    [Fact]
    public async Task PatchUsesIncrementalValidationForChangedEmployeeAndCoverageCells()
    {
        await using var factory = new RosterApiFactory();
        using var client = factory.CreateClient();
        Guid versionId;
        Guid employeeId;
        Guid nightShiftId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<DataContext>();
            var unit = new Department { Id = Guid.NewGuid(), Name = "Incremental Unit" };
            employeeId = Guid.NewGuid();
            var employee = new Employee
            {
                Id = employeeId,
                DepartmentId = unit.Id,
                Name = "Employee",
                Status = "ACTIVE",
                ContractHoursPerWeek = 40,
                EntryDate = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            };
            var horizon = new Horizon
            {
                Id = Guid.NewGuid(),
                DepartmentId = unit.Id,
                StartDate = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
                EndDate = new DateTime(2026, 3, 28, 0, 0, 0, DateTimeKind.Utc)
            };
            var version = new RosterVersion
            {
                Id = Guid.NewGuid(),
                HorizonId = horizon.Id,
                VersionNumber = 1,
                Status = "DRAFT",
                CreatedDate = DateTime.UtcNow
            };
            versionId = version.Id;
            var day = new ShiftType
            {
                Id = Guid.NewGuid(),
                DepartmentId = unit.Id,
                Code = "D",
                StartTime = TimeSpan.FromHours(8),
                EndTime = TimeSpan.FromHours(16),
                DurationMinutes = 480
            };
            var night = new ShiftType
            {
                Id = Guid.NewGuid(),
                DepartmentId = unit.Id,
                Code = "N",
                StartTime = TimeSpan.FromHours(22),
                EndTime = TimeSpan.FromHours(6),
                DurationMinutes = 480,
                IsNightShift = true
            };
            nightShiftId = night.Id;
            db.AddRange(unit, employee, horizon, version, day, night);
            db.Assignments.AddRange(
                new Assignment
                {
                    Id = Guid.NewGuid(),
                    RosterVersionId = version.Id,
                    EmployeeId = employee.Id,
                    Date = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
                    ShiftTypeId = day.Id
                },
                new Assignment
                {
                    Id = Guid.NewGuid(),
                    RosterVersionId = version.Id,
                    EmployeeId = employee.Id,
                    Date = new DateTime(2026, 3, 2, 0, 0, 0, DateTimeKind.Utc),
                    ShiftTypeId = day.Id
                });
            db.Demands.AddRange(
                new Demand
                {
                    Id = Guid.NewGuid(),
                    DepartmentId = unit.Id,
                    Date = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
                    ShiftTypeId = day.Id,
                    MinHeadcount = 1,
                    MaxHeadcount = 1
                },
                new Demand
                {
                    Id = Guid.NewGuid(),
                    DepartmentId = unit.Id,
                    Date = new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc),
                    ShiftTypeId = night.Id,
                    MinHeadcount = 1,
                    MaxHeadcount = 1
                });
            await db.SaveChangesAsync();
        }

        using var response = await client.PatchAsJsonAsync(
            $"/api/rosters/{versionId}/assignments",
            new[]
            {
                new PatchAssignmentDto
                {
                    EmployeeId = employeeId,
                    Date = new DateTime(2026, 3, 1),
                    ShiftTypeId = nightShiftId,
                    IsLocked = false
                }
            });
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Contains(result.GetProperty("violations").EnumerateArray(),
            item => item.GetProperty("ruleCode").GetString() == "H3");
        Assert.Contains(result.GetProperty("coverageGaps").EnumerateArray(),
            item => item.GetProperty("shiftType").GetString() == "D");
        Assert.DoesNotContain(result.GetProperty("coverageGaps").EnumerateArray(),
            item => item.GetProperty("shiftType").GetString() == "N");
    }
}
