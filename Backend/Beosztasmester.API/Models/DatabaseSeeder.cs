using Beosztasmester.Models.Data;
using Microsoft.EntityFrameworkCore;

namespace Beosztasmester.Models;

public static class DatabaseSeeder
{
    public static async Task SeedAsync(DataContext context, CancellationToken cancellationToken = default)
    {
        if (await context.Department.IgnoreQueryFilters().AnyAsync(cancellationToken))
        {
            await UpdateExistingSeedDataAsync(context, cancellationToken);
            return;
        }

        var internalMedicine = new Department
        {
            Id = Guid.Parse("d0000000-0000-4000-8000-000000000001"),
            Name = "Internal Medicine"
        };
        var emergencyDepartment = new Department { Name = "Emergency Department" };
        var surgicalDepartment = new Department { Name = "Surgical Department" };
        var intensiveCareUnit = new Department { Name = "Intensive Care Unit" };
        var diagnosticImaging = new Department { Name = "Diagnostic Imaging" };
        var otherDepartments = new[]
        {
            emergencyDepartment,
            surgicalDepartment,
            intensiveCareUnit,
            diagnosticImaging
        };
        var departments = new Department[]
        {
            internalMedicine,
            emergencyDepartment,
            surgicalDepartment,
            intensiveCareUnit,
            diagnosticImaging
        };
        context.Department.AddRange(departments);
        await context.SaveChangesAsync(cancellationToken);

        var competencies = new[]
        {
            new Competency { Id = Guid.Parse("c0000000-0000-4000-8000-000000000001"), Code = "RN", Name = "Registered Nurse" },
            new Competency { Id = Guid.Parse("c0000000-0000-4000-8000-000000000002"), Code = "SENIOR", Name = "Senior" },
            new Competency { Code = "STOCK", Name = "Stock handling" },
            new Competency { Code = "SUPERVISOR", Name = "Supervisor" },
            new Competency { Code = "FIRSTAID", Name = "First aid" },
            new Competency { Code = "FORKLIFT", Name = "Forklift operation" }
        };
        context.Competencies.AddRange(competencies);
        await context.SaveChangesAsync(cancellationToken);

        var employees = new[]
        {
            CreateSeedEmployee("Kovács Anna", internalMedicine.Id, 40, 1, Guid.Parse("a0000000-0000-4000-8000-000000000001")),
            CreateSeedEmployee("Nagy Péter", internalMedicine.Id, 32, 2, Guid.Parse("a0000000-0000-4000-8000-000000000002")),
            CreateSeedEmployee("Szabó Eszter", internalMedicine.Id, 40, 3, Guid.Parse("a0000000-0000-4000-8000-000000000003")),
            CreateSeedEmployee("Tóth Gábor", internalMedicine.Id, 32, 4, Guid.Parse("a0000000-0000-4000-8000-000000000004")),
            CreateSeedEmployee("Varga Zsófia", internalMedicine.Id, 40, 5, Guid.Parse("a0000000-0000-4000-8000-000000000005")),
            CreateSeedEmployee("Horváth Bence", internalMedicine.Id, 32, 6, Guid.Parse("a0000000-0000-4000-8000-000000000006")),
            CreateSeedEmployee("Balogh László", emergencyDepartment.Id, 40, 7),
            CreateSeedEmployee("Farkas Judit", surgicalDepartment.Id, 32, 8),
            CreateSeedEmployee("Kiss Máté", intensiveCareUnit.Id, 40, 9),
            CreateSeedEmployee("Molnár Réka", diagnosticImaging.Id, 32, 10)
        };
        context.Employees.AddRange(employees);
        await context.SaveChangesAsync(cancellationToken);

        var shiftTypes = new List<ShiftType>
        {
            new ShiftType { DepartmentId = internalMedicine.Id, Code = "M", StartTime = TimeSpan.FromHours(6), EndTime = TimeSpan.FromHours(14), DurationMinutes = 480 },
            new ShiftType { DepartmentId = internalMedicine.Id, Code = "A", StartTime = TimeSpan.FromHours(14), EndTime = TimeSpan.FromHours(22), DurationMinutes = 480 },
            new ShiftType { DepartmentId = internalMedicine.Id, Code = "N", StartTime = TimeSpan.FromHours(22), EndTime = TimeSpan.FromHours(6), DurationMinutes = 480, IsNightShift = true },
            new ShiftType { DepartmentId = internalMedicine.Id, Code = "D", StartTime = TimeSpan.FromHours(8), EndTime = TimeSpan.FromHours(16), DurationMinutes = 480 },
            new ShiftType { DepartmentId = internalMedicine.Id, Code = "P", StartTime = TimeSpan.FromHours(10), EndTime = TimeSpan.FromHours(18), DurationMinutes = 480 }
        };
        foreach (var unit in otherDepartments)
        {
            shiftTypes.AddRange(CreateStandardShiftTypes(unit.Id));
        }
        context.ShiftTypes.AddRange(shiftTypes);
        await context.SaveChangesAsync(cancellationToken);
        var internalMedicineShiftTypes = shiftTypes
            .Where(shiftType => shiftType.DepartmentId == internalMedicine.Id)
            .ToArray();

        var employeeCompetencies = Enumerable.Range(0, employees.Length)
            .Select(index => new EmployeeCompetency
            {
                EmployeeId = employees[index].Id,
                CompetencyId = competencies[index % competencies.Length].Id,
                ValidFrom = DateTime.UtcNow.Date.AddYears(-1)
            })
            .ToArray();
        context.EmployeeCompetencies.AddRange(employeeCompetencies);

        var baseDate = DateTime.UtcNow.Date;
        var horizons = Enumerable.Range(0, 5)
            .Select(index => new Horizon
            {
                DepartmentId = internalMedicine.Id,
                StartDate = baseDate.AddDays(index * 7),
                EndDate = baseDate.AddDays(index * 7 + 27),
                Status = index == 0 ? "DRAFT" : "ACTIVE"
            })
            .ToArray();
        context.Horizons.AddRange(horizons);
        await context.SaveChangesAsync(cancellationToken);

        var rosterVersions = Enumerable.Range(0, 5)
            .Select(index => new RosterVersion
            {
                HorizonId = horizons[index].Id,
                VersionNumber = 1,
                Status = index == 0 ? "Draft" : "Published",
                CreatedBy = "Seeder",
                CreatedDate = DateTime.UtcNow,
                ObjectiveValue = 100 + index
            })
            .ToArray();
        context.RosterVersions.AddRange(rosterVersions);

        var demands = Enumerable.Range(0, 5)
            .Select(index => new Demand
            {
                DepartmentId = internalMedicine.Id,
                Date = baseDate.AddDays(index),
                ShiftTypeId = internalMedicineShiftTypes[index % internalMedicineShiftTypes.Length].Id,
                CompetencyId = competencies[index].Id,
                MinHeadcount = 1,
                MaxHeadcount = 3
            })
            .ToArray();
        context.Demands.AddRange(demands);

        var demandTemplates = Enumerable.Range(0, 5)
            .Select(index => new DemandTemplate
            {
                DepartmentId = internalMedicine.Id,
                DayOfWeek = (DayOfWeek)(index + 1),
                ShiftTypeId = internalMedicineShiftTypes[index % internalMedicineShiftTypes.Length].Id,
                CompetencyId = competencies[index].Id,
                MinHeadcount = 1,
                MaxHeadcount = 2
            })
            .ToArray();
        context.DemandTemplates.AddRange(demandTemplates);

        var requests = Enumerable.Range(0, 5)
            .Select(index => new Request
            {
                EmployeeId = employees[index].Id,
                Date = baseDate.AddDays(index + 1),
                Type = "SHIFT_PREFERENCE",
                ShiftTypeId = shiftTypes[index].Id,
                Priority = index + 1,
                Status = "Pending"
            })
            .ToArray();
        context.Requests.AddRange(requests);

        var unavailabilities = Enumerable.Range(0, 5)
            .Select(index => new Unavailability
            {
                EmployeeId = employees[index + 5].Id,
                Type = "Vacation",
                StartDate = baseDate.AddDays(index + 10),
                EndDate = baseDate.AddDays(index + 12),
                Reason = "Seeded sample data"
            })
            .ToArray();
        context.Unavailabilities.AddRange(unavailabilities);

        var rules = Enumerable.Range(0, 5)
            .Select(index => new Rule
            {
                DepartmentId = internalMedicine.Id,
                TypeCode = $"MAX_CONSECUTIVE_NIGHTS_{index + 1}",
                Scope = "Department",
                IsHard = index < 3,
                Weight = 10 + index,
                ParametersJson = """{"max":3}""",
                IsActive = true
            })
            .ToArray();
        context.Rules.AddRange(rules);

        var internalMedicineEmployees = employees
            .Where(employee => employee.DepartmentId == internalMedicine.Id)
            .ToArray();
        var assignments = Enumerable.Range(0, 10)
            .Select(index => new Assignment
            {
                RosterVersion = rosterVersions[index % rosterVersions.Length],
                EmployeeId = internalMedicineEmployees[index % internalMedicineEmployees.Length].Id,
                Date = baseDate.AddDays(index / 2),
                ShiftTypeId = internalMedicineShiftTypes[index % internalMedicineShiftTypes.Length].Id,
                IsLocked = index % 2 == 0,
                Source = index % 2 == 0 ? "Manual" : "Solver"
            })
            .ToArray();
        context.Assignments.AddRange(assignments);

        var auditEntries = Enumerable.Range(1, 5)
            .Select(index => new AuditEntry
            {
                Entity = nameof(Employee),
                EntityId = employees[index - 1].Id,
                Operation = "Seed",
                UserId = Guid.NewGuid(),
                ChangesJson = """{"source":"dummy seed data"}"""
            })
            .ToArray();
        context.AuditEntries.AddRange(auditEntries);

        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task UpdateExistingSeedDataAsync(
        DataContext context,
        CancellationToken cancellationToken)
    {
        var departments = await context.Department.IgnoreQueryFilters().ToListAsync(cancellationToken);
        var departmentsByName = new Dictionary<string, Department>(StringComparer.OrdinalIgnoreCase);
        foreach (var department in departments)
        {
            departmentsByName.TryAdd(department.Name, department);
        }

        var departmentNames = new[]
        {
            "Emergency Department",
            "Surgical Department",
            "Intensive Care Unit",
            "Diagnostic Imaging"
        };
        foreach (var name in departmentNames)
        {
            if (departmentsByName.ContainsKey(name))
            {
                continue;
            }

            var department = new Department { Name = name };
            departmentsByName.Add(name, department);
            context.Department.Add(department);
        }
        await context.SaveChangesAsync(cancellationToken);

        var legacyEmployeeNames = new[]
        {
            (LegacyName: "Employee 07", Name: "Balogh László", DepartmentName: "Emergency Department"),
            (LegacyName: "Employee 08", Name: "Farkas Judit", DepartmentName: "Surgical Department"),
            (LegacyName: "Employee 09", Name: "Kiss Máté", DepartmentName: "Intensive Care Unit"),
            (LegacyName: "Employee 10", Name: "Molnár Réka", DepartmentName: "Diagnostic Imaging")
        };
        var legacyNames = legacyEmployeeNames.Select(item => item.LegacyName).ToArray();
        var employees = await context.Employees.IgnoreQueryFilters().ToListAsync(cancellationToken);
        foreach (var employee in employees.Where(employee => legacyNames.Contains(employee.Name)))
        {
            var seed = legacyEmployeeNames.Single(item => item.LegacyName == employee.Name);
            employee.Name = seed.Name;
            employee.DepartmentId = departmentsByName[seed.DepartmentName].Id;
        }
        await context.SaveChangesAsync(cancellationToken);

        await RepairSeedAssignmentsAsync(context, employees, cancellationToken);

        var departmentIdsWithShiftTypes = await context.ShiftTypes
            .IgnoreQueryFilters()
            .Select(shiftType => shiftType.DepartmentId)
            .Distinct()
            .ToListAsync(cancellationToken);
        foreach (var name in departmentNames)
        {
            var department = departmentsByName[name];
            if (!departmentIdsWithShiftTypes.Contains(department.Id))
            {
                context.ShiftTypes.AddRange(CreateStandardShiftTypes(department.Id));
            }
        }

        var seededHorizonIds = context.RosterVersions
            .Where(version => version.CreatedBy == "Seeder")
            .Select(version => version.HorizonId);
        var staleSeedRuns = await context.SolverRuns
            .Where(run => run.Status.ToUpper() == "QUEUED" &&
                seededHorizonIds.Contains(run.HorizonId))
            .ToListAsync(cancellationToken);
        foreach (var run in staleSeedRuns)
        {
            run.Status = "DONE";
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task RepairSeedAssignmentsAsync(
        DataContext context,
        IReadOnlyCollection<Employee> employees,
        CancellationToken cancellationToken)
    {
        var employeesByDepartment = employees
            .GroupBy(employee => employee.DepartmentId)
            .ToDictionary(group => group.Key, group => group.ToArray());
        var seededAssignments = await context.Assignments
            .Include(assignment => assignment.Employee)
            .Include(assignment => assignment.RosterVersion)
                .ThenInclude(version => version.Horizon)
            .Where(assignment => assignment.RosterVersion.CreatedBy == "Seeder")
            .ToListAsync(cancellationToken);

        foreach (var assignmentsForDay in seededAssignments.GroupBy(assignment => new
                 {
                     DepartmentId = assignment.RosterVersion.Horizon.DepartmentId,
                     Date = assignment.Date.Date
                 }))
        {
            if (!employeesByDepartment.TryGetValue(assignmentsForDay.Key.DepartmentId, out var departmentEmployees))
            {
                continue;
            }

            var assignedEmployeeIds = new HashSet<Guid>();
            foreach (var assignment in assignmentsForDay)
            {
                if (assignment.Employee.DepartmentId == assignmentsForDay.Key.DepartmentId)
                {
                    assignedEmployeeIds.Add(assignment.EmployeeId);
                    continue;
                }

                var replacement = departmentEmployees.FirstOrDefault(
                    employee => !assignedEmployeeIds.Contains(employee.Id));
                if (replacement is null)
                {
                    continue;
                }

                assignment.Employee = replacement;
                assignment.EmployeeId = replacement.Id;
                assignedEmployeeIds.Add(replacement.Id);
            }
        }
    }

    private static ShiftType[] CreateStandardShiftTypes(Guid departmentId) =>
    [
        new ShiftType
        {
            DepartmentId = departmentId,
            Code = "D",
            StartTime = TimeSpan.FromHours(8),
            EndTime = TimeSpan.FromHours(16),
            DurationMinutes = 480
        },
        new ShiftType
        {
            DepartmentId = departmentId,
            Code = "A",
            StartTime = TimeSpan.FromHours(14),
            EndTime = TimeSpan.FromHours(22),
            DurationMinutes = 480
        },
        new ShiftType
        {
            DepartmentId = departmentId,
            Code = "N",
            StartTime = TimeSpan.FromHours(22),
            EndTime = TimeSpan.FromHours(6),
            DurationMinutes = 480,
            IsNightShift = true
        }
    ];

    private static Employee CreateSeedEmployee(
        string name,
        Guid departmentId,
        int contractHoursPerWeek,
        int monthsOfService,
        Guid? id = null) =>
        new()
        {
            Id = id ?? Guid.Empty,
            DepartmentId = departmentId,
            Name = name,
            Status = "Active",
            ContractHoursPerWeek = contractHoursPerWeek,
            EntryDate = DateTime.UtcNow.Date.AddMonths(-monthsOfService)
        };
}
