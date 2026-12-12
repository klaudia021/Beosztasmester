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
        var oldShift = roster.FirstOrDefault(item =>
            item.EmployeeId == change.EmployeeId && item.Date == change.Date)?.ShiftType;
        var after = roster.Where(item =>
                item.EmployeeId != change.EmployeeId || item.Date != change.Date)
            .ToList();
        if (!string.IsNullOrWhiteSpace(change.ShiftType))
            after.Add(new RosterAssignment(change.EmployeeId, change.Date, change.ShiftType));

        var maximumWindow = effectiveRules
            .Select(rule => registry.Find(rule.Type)?.MaxHorizonDays ?? 0)
            .DefaultIfEmpty(1)
            .Max();
        var scope = new ValidationScope(
            change.EmployeeId,
            change.Date.AddDays(-maximumWindow),
            change.Date.AddDays(maximumWindow),
            new[] { oldShift, change.ShiftType }
                .Where(type => !string.IsNullOrWhiteSpace(type))
                .Select(type => (change.Date, type!))
                .ToHashSet());
        return Evaluate(after, effectiveRules, context, scope);
    }

    private IReadOnlyList<RuleConfiguration> EffectiveRules(IReadOnlyList<RuleConfiguration>? rules)
    {
        var configured = rules ?? [];
        var configuredKeys = configured.Select(rule => registry.Find(rule.Type)?.Key)
            .Where(key => key is not null).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var defaults = registry.Definitions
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
        var gaps = rules.Select(rule => registry.Find(rule.Type))
            .OfType<IRuleTypeDefinition>()
            .Where(definition => definition.Code == "H1")
            .SelectMany(_ => context.Demand)
            .Where(demand => scope?.CoverageCells is null ||
                             scope.CoverageCells.Contains((demand.Date, demand.ShiftType)))
            .Select(demand =>
            {
                var assigned = roster.Count(item => item.Date == demand.Date &&
                    item.ShiftType == demand.ShiftType &&
                    (demand.Skill is null ||
                     context.Employees.TryGetValue(item.EmployeeId, out var employee) &&
                     employee.Skills.Contains(demand.Skill)));
                return new CoverageGap(demand.Date, demand.ShiftType, demand.Skill, demand.Minimum, assigned);
            })
            .Where(gap => gap.Assigned < gap.Required)
            .ToArray();

        return new RosterValidationResult(
            violations,
            breakdown,
            breakdown.Sum(item => item.Penalty),
            gaps);
    }
}
