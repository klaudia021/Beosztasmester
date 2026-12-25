using Beosztasmester.Models.Validation;
using Beosztasmester.Services.RuleCatalog;

namespace Beosztasmester.Services;

public interface IRosterValidator
{
    RosterValidationResult Validate(
        IReadOnlyList<RosterAssignment> roster,
        IReadOnlyList<RuleConfiguration>? rules,
        RosterValidationContext context);

    RosterValidationResult ValidateChange(
        IReadOnlyList<RosterAssignment> roster,
        RosterChange change,
        IReadOnlyList<RuleConfiguration>? rules,
        RosterValidationContext context);

    /// <summary>
    /// Evaluates <paramref name="roster"/> in the scope of <paramref name="change"/>,
    /// with the scope derived from the state before the change. This allows callers
    /// to compare the same scoped window before and after a patch.
    /// </summary>
    RosterValidationResult ValidateChangeScope(
        IReadOnlyList<RosterAssignment> roster,
        IReadOnlyList<RosterAssignment> beforeRoster,
        RosterChange change,
        IReadOnlyList<RuleConfiguration>? rules,
        RosterValidationContext context);
}

public sealed class RosterValidator(RuleTypeRegistry registry) : IRosterValidator
{
    public RosterValidationResult Validate(
        IReadOnlyList<RosterAssignment> roster,
        IReadOnlyList<RuleConfiguration>? rules,
        RosterValidationContext context) =>
        Evaluate(roster, EffectiveRules(rules), context, null);

    public RosterValidationResult ValidateChange(
        IReadOnlyList<RosterAssignment> roster,
        RosterChange change,
        IReadOnlyList<RuleConfiguration>? rules,
        RosterValidationContext context)
    {
        var effectiveRules = EffectiveRules(rules);
        var after = ApplyChange(roster, change);
        var scope = BuildScope(roster, change, effectiveRules);
        return Evaluate(after, effectiveRules, context, scope);
    }

    public RosterValidationResult ValidateChangeScope(
        IReadOnlyList<RosterAssignment> roster,
        IReadOnlyList<RosterAssignment> beforeRoster,
        RosterChange change,
        IReadOnlyList<RuleConfiguration>? rules,
        RosterValidationContext context)
    {
        var effectiveRules = EffectiveRules(rules);
        var scope = BuildScope(beforeRoster, change, effectiveRules);
        return Evaluate(roster, effectiveRules, context, scope);
    }

    private static IReadOnlyList<RosterAssignment> ApplyChange(
        IReadOnlyList<RosterAssignment> roster,
        RosterChange change)
    {
        var after = roster.Where(item =>
                item.EmployeeId != change.EmployeeId || item.Date != change.Date)
            .ToList();
        if (!string.IsNullOrWhiteSpace(change.ShiftType))
            after.Add(new RosterAssignment(change.EmployeeId, change.Date, change.ShiftType));
        return after;
    }

    private ValidationScope BuildScope(
        IReadOnlyList<RosterAssignment> beforeRoster,
        RosterChange change,
        IReadOnlyList<RuleConfiguration> effectiveRules)
    {
        var oldShift = beforeRoster.FirstOrDefault(item =>
            item.EmployeeId == change.EmployeeId && item.Date == change.Date)?.ShiftType;
        var maximumWindow = effectiveRules
            .Select(rule => registry.Find(rule.Type)?.MaxHorizonDays ?? 0)
            .DefaultIfEmpty(1)
            .Max();
        return new ValidationScope(
            change.EmployeeId,
            change.Date.AddDays(-maximumWindow),
            change.Date.AddDays(maximumWindow),
            new[] { oldShift, change.ShiftType }
                .Where(type => !string.IsNullOrWhiteSpace(type))
                .Select(type => (change.Date, type!))
                .ToHashSet());
    }

    private IReadOnlyList<RuleConfiguration> EffectiveRules(IReadOnlyList<RuleConfiguration>? rules)
    {
        var configured = rules ?? [];
        var configuredKeys = configured.Select(rule => registry.Find(rule.Type)?.Key)
            .Where(key => key is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var defaults = registry.Definitions
            .Where(definition => definition.IsActiveByDefault)
            .Where(definition => !configuredKeys.Contains(definition.Key))
            .Select(definition => new RuleConfiguration(
                definition.Key,
                definition.DefaultIsHard,
                1,
                definition.Key == "MIN_DAYS_OFF" ? """{"days":0}""" : "{}")
            {
                RuleCode = definition.Code
            });
        return configured.Where(rule => rule.IsActive).Concat(defaults).ToArray();
    }

    private RosterValidationResult Evaluate(
        IReadOnlyList<RosterAssignment> roster,
        IReadOnlyList<RuleConfiguration> rules,
        RosterValidationContext context,
        ValidationScope? scope)
    {
        var violations = new List<RosterRuleViolation>();
        foreach (var rule in rules)
        {
            var definition = registry.Find(rule.Type);
            if (definition is null)
                continue;
            var configured = rule with { RuleCode = definition.Code };
            violations.AddRange(definition.Evaluate(roster, configured, context, scope));
        }

        var breakdown = violations
            .Where(item => item.Severity == "SOFT")
            .GroupBy(item => (item.RuleCode, item.RuleKey))
            .Select(group => new SoftRulePenalty(group.Key.RuleCode, group.Key.RuleKey,
                group.Sum(item => item.Penalty)))
            .OrderBy(item => item.RuleCode)
            .ToArray();
        var hasCoverageRule = rules
            .Select(rule => registry.Find(rule.Type))
            .Any(definition => definition?.Code == "H1");
        var coverage = hasCoverageRule
            ? context.Demand
                .Where(demand => scope?.CoverageCells is null ||
                                 scope.CoverageCells.Contains((demand.Date, demand.ShiftType)))
                .Select(demand =>
                {
                    var assigned = roster.Count(item => item.Date == demand.Date &&
                        item.ShiftType == demand.ShiftType &&
                        (demand.Skill is null ||
                         context.Employees.TryGetValue(item.EmployeeId, out var employee) &&
                         employee.Skills.Contains(demand.Skill)));
                    return new CoverageStatus(
                        demand.Date,
                        demand.ShiftType,
                        demand.Skill,
                        demand.Minimum,
                        demand.Maximum,
                        assigned);
                })
                .ToArray()
            : [];
        var gaps = coverage
            .Where(status => status.Assigned < status.Required)
            .Select(status => new CoverageGap(
                status.Date,
                status.ShiftType,
                status.Skill,
                status.Required,
                status.Assigned))
            .ToArray();

        return new RosterValidationResult(
            violations,
            breakdown,
            breakdown.Sum(item => item.Penalty),
            gaps,
            coverage);
    }
}
