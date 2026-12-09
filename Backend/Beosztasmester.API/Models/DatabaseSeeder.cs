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
            await SeedPlanningDemoDataAsync(context, cancellationToken);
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

        var shiftTypes = new List<ShiftType>(CreateStandardShiftTypes(internalMedicine.Id));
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

        var baseDate = GetNextMonday(DateTime.UtcNow.Date);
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
        await SeedPlanningDemoDataAsync(context, cancellationToken);
    }

    private static async Task UpdateExistingSeedDataAsync(
        DataContext context,
        CancellationToken cancellationToken)
    {
        var departments = await context.Department
            .IgnoreQueryFilters()
            .Where(department => department.DeletedAtUtc == null)
            .ToListAsync(cancellationToken);
        var departmentsByName = new Dictionary<string, Department>(StringComparer.OrdinalIgnoreCase);
        foreach (var department in departments)
        {
            departmentsByName.TryAdd(department.Name, department);
        }

        var departmentNames = new[]
        {
            "Internal Medicine",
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
            (LegacyName: "Employee 01", Name: "Kovács Anna", DepartmentName: "Internal Medicine"),
            (LegacyName: "Employee 02", Name: "Nagy Péter", DepartmentName: "Internal Medicine"),
            (LegacyName: "Employee 03", Name: "Szabó Eszter", DepartmentName: "Internal Medicine"),
            (LegacyName: "Employee 04", Name: "Tóth Gábor", DepartmentName: "Internal Medicine"),
            (LegacyName: "Employee 05", Name: "Varga Zsófia", DepartmentName: "Internal Medicine"),
            (LegacyName: "Employee 06", Name: "Horváth Bence", DepartmentName: "Internal Medicine"),
            (LegacyName: "Employee 07", Name: "Balogh László", DepartmentName: "Emergency Department"),
            (LegacyName: "Employee 08", Name: "Farkas Judit", DepartmentName: "Surgical Department"),
            (LegacyName: "Employee 09", Name: "Kiss Máté", DepartmentName: "Intensive Care Unit"),
            (LegacyName: "Employee 10", Name: "Molnár Réka", DepartmentName: "Diagnostic Imaging")
        };
        var legacyNames = legacyEmployeeNames.Select(item => item.LegacyName).ToArray();
        var employees = await context.Employees.IgnoreQueryFilters().ToListAsync(cancellationToken);
        foreach (var employee in employees.Where(employee =>
                     employee.DeletedAtUtc is null &&
                     legacyNames.Contains(employee.Name)))
        {
            var seed = legacyEmployeeNames.Single(item => item.LegacyName == employee.Name);
            employee.Name = seed.Name;
            employee.DepartmentId = departmentsByName[seed.DepartmentName].Id;
        }
        await context.SaveChangesAsync(cancellationToken);

        await RepairSeedAssignmentsAsync(context, employees, cancellationToken);

        var departmentIdsWithShiftTypes = await context.ShiftTypes
            .IgnoreQueryFilters()
            .Where(shiftType => shiftType.DeletedAtUtc == null)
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
            .Where(run => (run.Status.ToUpper() == "QUEUED" || run.Status.ToUpper() == "RUNNING") &&
                seededHorizonIds.Contains(run.HorizonId))
            .ToListAsync(cancellationToken);
        foreach (var run in staleSeedRuns)
        {
            run.Status = "DONE";
        }

        var obsoleteHorizonIds = await context.RosterVersions
            .IgnoreQueryFilters()
            .Where(version => version.CreatedBy == "Seeder")
            .Select(version => version.HorizonId)
            .Distinct()
            .ToListAsync(cancellationToken);
        var obsoleteSeedHorizons = await context.Horizons
            .IgnoreQueryFilters()
            .Where(horizon =>
                horizon.DeletedAtUtc == null &&
                obsoleteHorizonIds.Contains(horizon.Id) &&
                horizon.Department.Name.StartsWith("Department "))
            .ToListAsync(cancellationToken);
        foreach (var horizon in obsoleteSeedHorizons)
        {
            horizon.DeletedAtUtc = DateTime.UtcNow;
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
            StartTime = TimeSpan.FromHours(6),
            EndTime = TimeSpan.FromHours(14),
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

    private static async Task SeedPlanningDemoDataAsync(
        DataContext context,
        CancellationToken cancellationToken)
    {
        var internalMedicine = await context.Department
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(
                department => department.Name == "Internal Medicine" && department.DeletedAtUtc == null,
                cancellationToken);
        if (internalMedicine is null)
        {
            internalMedicine = new Department { Name = "Internal Medicine" };
            context.Department.Add(internalMedicine);
            await context.SaveChangesAsync(cancellationToken);
        }

        await EnsureDemoEmployeesAsync(context, internalMedicine.Id, cancellationToken);
        await RepairSeedShiftTypesAsync(context, internalMedicine.Id, cancellationToken);

        var shiftTypes = await context.ShiftTypes
            .Where(shiftType => shiftType.DepartmentId == internalMedicine.Id)
            .OrderBy(shiftType => shiftType.StartTime)
            .ToListAsync(cancellationToken);
        var standardShifts = new[]
        {
            GetStandardShift(shiftTypes, "D", TimeSpan.FromHours(6), TimeSpan.FromHours(14)),
            GetStandardShift(shiftTypes, "A", TimeSpan.FromHours(14), TimeSpan.FromHours(22)),
            GetStandardShift(shiftTypes, "N", TimeSpan.FromHours(22), TimeSpan.FromHours(6))
        };

        var firstStartDate = GetNextMonday(DateTime.UtcNow.Date);
        var allHorizons = await context.Horizons
            .IgnoreQueryFilters()
            .Where(horizon => horizon.DepartmentId == internalMedicine.Id)
            .ToListAsync(cancellationToken);
        var activeHorizons = new List<Horizon>();
        for (var index = 0; index < 5; index++)
        {
            var startDate = firstStartDate.AddDays(index * 7);
            var endDate = startDate.AddDays(27);
            var horizon = allHorizons.FirstOrDefault(item =>
                item.StartDate.Date == startDate.Date && item.EndDate.Date == endDate.Date);
            if (horizon is null)
            {
                horizon = new Horizon
                {
                    DepartmentId = internalMedicine.Id,
                    StartDate = startDate,
                    EndDate = endDate,
                    Status = "DRAFT"
                };
                context.Horizons.Add(horizon);
                allHorizons.Add(horizon);
            }

            if (horizon.DeletedAtUtc is null)
            {
                activeHorizons.Add(horizon);
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        await EnsureDemoDemandAsync(context, internalMedicine.Id, activeHorizons, standardShifts, cancellationToken);
    }

    private static async Task EnsureDemoEmployeesAsync(
        DataContext context,
        Guid departmentId,
        CancellationToken cancellationToken)
    {
        var employeeSeeds = new[]
        {
            (Name: "Kovács Anna", LegacyName: "Employee 01", Hours: 40, Months: 1),
            (Name: "Nagy Péter", LegacyName: "Employee 02", Hours: 32, Months: 2),
            (Name: "Szabó Eszter", LegacyName: "Employee 03", Hours: 40, Months: 3),
            (Name: "Tóth Gábor", LegacyName: "Employee 04", Hours: 32, Months: 4),
            (Name: "Varga Zsófia", LegacyName: "Employee 05", Hours: 40, Months: 5),
            (Name: "Horváth Bence", LegacyName: "Employee 06", Hours: 32, Months: 6)
        };
        var employees = await context.Employees
            .IgnoreQueryFilters()
            .ToListAsync(cancellationToken);

        foreach (var seed in employeeSeeds)
        {
            if (employees.Any(employee =>
                    employee.DeletedAtUtc is null &&
                    employee.DepartmentId == departmentId &&
                    employee.Name == seed.Name))
            {
                continue;
            }

            var legacyEmployee = employees.FirstOrDefault(employee =>
                employee.DeletedAtUtc is null &&
                employee.Name == seed.LegacyName);
            if (legacyEmployee is not null)
            {
                legacyEmployee.Name = seed.Name;
                legacyEmployee.DepartmentId = departmentId;
                continue;
            }

            if (employees.Any(employee => employee.Name == seed.Name))
            {
                continue;
            }

            var employee = CreateSeedEmployee(seed.Name, departmentId, seed.Hours, seed.Months);
            context.Employees.Add(employee);
            employees.Add(employee);
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static async Task RepairSeedShiftTypesAsync(
        DataContext context,
        Guid internalMedicineId,
        CancellationToken cancellationToken)
    {
        var shiftTypes = await context.ShiftTypes
            .IgnoreQueryFilters()
            .Where(shiftType => shiftType.DeletedAtUtc == null)
            .ToListAsync(cancellationToken);

        foreach (var shiftType in shiftTypes)
        {
            if (shiftType.Code == "D" &&
                shiftType.StartTime == TimeSpan.FromHours(8) &&
                shiftType.EndTime == TimeSpan.FromHours(16) &&
                shiftType.DurationMinutes == 480)
            {
                shiftType.StartTime = TimeSpan.FromHours(6);
                shiftType.EndTime = TimeSpan.FromHours(14);
            }

            if (shiftType.DepartmentId == internalMedicineId &&
                shiftType.DurationMinutes == 480 &&
                ((shiftType.Code == "M" &&
                  shiftType.StartTime == TimeSpan.FromHours(6) &&
                  shiftType.EndTime == TimeSpan.FromHours(14)) ||
                 (shiftType.Code == "P" &&
                  shiftType.StartTime == TimeSpan.FromHours(10) &&
                  shiftType.EndTime == TimeSpan.FromHours(18))))
            {
                shiftType.DeletedAtUtc = DateTime.UtcNow;
            }
        }

        var standardShiftDefinitions = new[]
        {
            (Code: "D", Start: TimeSpan.FromHours(6), End: TimeSpan.FromHours(14), Night: false),
            (Code: "A", Start: TimeSpan.FromHours(14), End: TimeSpan.FromHours(22), Night: false),
            (Code: "N", Start: TimeSpan.FromHours(22), End: TimeSpan.FromHours(6), Night: true)
        };
        foreach (var definition in standardShiftDefinitions)
        {
            if (shiftTypes.Any(shiftType =>
                    shiftType.DepartmentId == internalMedicineId &&
                    shiftType.DeletedAtUtc is null &&
                    shiftType.Code == definition.Code &&
                    shiftType.StartTime == definition.Start &&
                    shiftType.EndTime == definition.End &&
                    shiftType.DurationMinutes == 480))
            {
                continue;
            }

            context.ShiftTypes.Add(new ShiftType
            {
                DepartmentId = internalMedicineId,
                Code = definition.Code,
                StartTime = definition.Start,
                EndTime = definition.End,
                DurationMinutes = 480,
                IsNightShift = definition.Night
            });
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static ShiftType GetStandardShift(
        IReadOnlyCollection<ShiftType> shiftTypes,
        string code,
        TimeSpan start,
        TimeSpan end) =>
        shiftTypes.First(shiftType =>
            shiftType.Code == code &&
            shiftType.StartTime == start &&
            shiftType.EndTime == end &&
            shiftType.DurationMinutes == 480);

    private static async Task EnsureDemoDemandAsync(
        DataContext context,
        Guid departmentId,
        IReadOnlyCollection<Horizon> horizons,
        IReadOnlyCollection<ShiftType> shiftTypes,
        CancellationToken cancellationToken)
    {
        var demands = await context.Demands
            .IgnoreQueryFilters()
            .Where(demand => demand.DepartmentId == departmentId)
            .ToListAsync(cancellationToken);
        var demandKeys = demands
            .Select(demand => (Date: DateOnly.FromDateTime(demand.Date), demand.ShiftTypeId, demand.CompetencyId))
            .ToHashSet();
        var demandTemplates = await context.DemandTemplates
            .IgnoreQueryFilters()
            .Where(template => template.DepartmentId == departmentId)
            .ToListAsync(cancellationToken);
        var templateKeys = demandTemplates
            .Select(template => (template.DayOfWeek, template.ShiftTypeId, template.CompetencyId))
            .ToHashSet();

        foreach (var shiftType in shiftTypes)
        {
            foreach (var dayOfWeek in Enum.GetValues<DayOfWeek>())
            {
                if (!templateKeys.Add((dayOfWeek, shiftType.Id, null)))
                {
                    continue;
                }

                var (minimum, maximum) = GetExpectedHeadcount(shiftType.Code, dayOfWeek);
                context.DemandTemplates.Add(new DemandTemplate
                {
                    DepartmentId = departmentId,
                    DayOfWeek = dayOfWeek,
                    ShiftTypeId = shiftType.Id,
                    MinHeadcount = minimum,
                    MaxHeadcount = maximum
                });
            }
        }

        foreach (var horizon in horizons)
        {
            for (var date = horizon.StartDate.Date; date <= horizon.EndDate.Date; date = date.AddDays(1))
            {
                foreach (var shiftType in shiftTypes)
                {
                    if (!demandKeys.Add((DateOnly.FromDateTime(date), shiftType.Id, null)))
                    {
                        continue;
                    }

                    var (minimum, maximum) = GetExpectedHeadcount(
                        shiftType.Code,
                        date.DayOfWeek);
                    context.Demands.Add(new Demand
                    {
                        DepartmentId = departmentId,
                        Date = date,
                        ShiftTypeId = shiftType.Id,
                        MinHeadcount = minimum,
                        MaxHeadcount = maximum
                    });
                }
            }
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static (int Minimum, int Maximum) GetExpectedHeadcount(string shiftCode, DayOfWeek dayOfWeek)
    {
        var minimum = shiftCode == "D" && dayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)
            ? 2
            : 1;
        return (minimum, minimum + 1);
    }

    private static DateTime GetNextMonday(DateTime date) =>
        date.AddDays(((int)DayOfWeek.Monday - (int)date.DayOfWeek + 7) % 7);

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
