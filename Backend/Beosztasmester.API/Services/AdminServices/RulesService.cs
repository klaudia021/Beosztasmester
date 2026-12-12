using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Beosztasmester.Models;
using Beosztasmester.Models.Data;
using Beosztasmester.Models.DTOs;
using Beosztasmester.Services.RuleCatalog;

namespace Beosztasmester.Services;

public interface IRulesService
{
    Task<IEnumerable<RuleDto>> GetRulesAsync(Guid departmentId, bool? isActiveOnly);
    Task<RuleDto?> GetRuleByIdAsync(Guid id);
    Task<RuleDto> CreateRuleAsync(CreateRuleDto dto);
    Task<bool> UpdateRuleAsync(Guid id, CreateRuleDto dto);
    Task<bool> ToggleRuleStatusAsync(Guid id, bool isActive);
    Task<bool> DeleteRuleAsync(Guid id);

    // F10: Természetes nyelvű szabály feldolgozása (AI / Mocked LLM)
    Task<ParseRuleResponseDto> ParseNaturalLanguageRuleAsync(ParseRuleRequestDto dto);
}
public class RulesService : IRulesService
{
    private readonly DataContext _dataContext;
    private readonly RuleTypeRegistry _ruleTypes;

    public RulesService(DataContext c, RuleTypeRegistry ruleTypes)
    {
        _dataContext = c;
        _ruleTypes = ruleTypes;
    }
    public async Task<IEnumerable<RuleDto>> GetRulesAsync(Guid departmentId, bool? isActiveOnly)
    {
        var query = _dataContext.Rules.Where(r => r.DepartmentId == departmentId);

        if (isActiveOnly.HasValue && isActiveOnly.Value)
        {
            query = query.Where(r => r.IsActive);
        }

        return await query.Select(r => new RuleDto
        {
            Id = r.Id,
            DepartmentId = r.DepartmentId,
            TypeCode = r.TypeCode,
            Scope = r.Scope,
            ScopeRefId = r.ScopeRefId,
            IsHard = r.IsHard,
            Weight = r.Weight,
            ParametersJson = r.ParametersJson,
            IsActive = r.IsActive
        }).ToListAsync();
    }

    public async Task<RuleDto?> GetRuleByIdAsync(Guid id)
    {
        var rule = await _dataContext.Rules.FirstOrDefaultAsync(item => item.Id == id);
        if (rule == null) return null;

        return new RuleDto
        {
            Id = rule.Id,
            DepartmentId = rule.DepartmentId,
            TypeCode = rule.TypeCode,
            Scope = rule.Scope,
            ScopeRefId = rule.ScopeRefId,
            IsHard = rule.IsHard,
            Weight = rule.Weight,
            ParametersJson = rule.ParametersJson,
            IsActive = rule.IsActive
        };
    }

    public async Task<RuleDto> CreateRuleAsync(CreateRuleDto dto)
    {
        var type = ValidateRule(dto);

        var rule = new Rule
        {
            DepartmentId = dto.DepartmentId,
            TypeCode = type.Key,
            Scope = CanonicalScope(dto.Scope),
            ScopeRefId = dto.ScopeRefId,
            IsHard = dto.IsHard,
            Weight = dto.Weight,
            ParametersJson = dto.ParametersJson,
            IsActive = true
        };

        _dataContext.Rules.Add(rule);
        await _dataContext.SaveChangesAsync();

        return new RuleDto
        {
            Id = rule.Id,
            DepartmentId = rule.DepartmentId,
            TypeCode = rule.TypeCode,
            Scope = rule.Scope,
            ScopeRefId = rule.ScopeRefId,
            IsHard = rule.IsHard,
            Weight = rule.Weight,
            ParametersJson = rule.ParametersJson,
            IsActive = rule.IsActive
        };
    }

    public async Task<bool> UpdateRuleAsync(Guid id, CreateRuleDto dto)
    {
        var rule = await _dataContext.Rules.FirstOrDefaultAsync(item => item.Id == id);
        if (rule == null) return false;

        var type = ValidateRule(dto);

        rule.TypeCode = type.Key;
        rule.Scope = CanonicalScope(dto.Scope);
        rule.ScopeRefId = dto.ScopeRefId;
        rule.IsHard = dto.IsHard;
        rule.Weight = dto.Weight;
        rule.ParametersJson = dto.ParametersJson;

        await _dataContext.SaveChangesAsync();
        return true;
    }

    public async Task<bool> ToggleRuleStatusAsync(Guid id, bool isActive)
    {
        var rule = await _dataContext.Rules.FirstOrDefaultAsync(item => item.Id == id);
        if (rule == null) return false;

        rule.IsActive = isActive;
        await _dataContext.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteRuleAsync(Guid id)
    {
        var rule = await _dataContext.Rules.FirstOrDefaultAsync(item => item.Id == id);
        if (rule == null) return false;

        rule.DeletedAtUtc = DateTime.UtcNow;
        await _dataContext.SaveChangesAsync();
        return true;
    }

    /// <summary>
    /// F10: Szabadszöveges szabály értelmezése (NL Parsing).
    /// </summary>
    public async Task<ParseRuleResponseDto> ParseNaturalLanguageRuleAsync(ParseRuleRequestDto dto)
    {
        var text = dto.NaturalText.ToLower().Trim();

        // Példa kétértelműségi vizsgálatra (Specifikáció elvárás!)
        if (text.Contains("szerdánként nem dolgozhat") && !text.Contains("kovács") && !text.Contains("péter"))
        {
            return new ParseRuleResponseDto
            {
                NeedsClarification = true,
                ClarificationQuestion = "Melyik dolgozóra vonatkozik a szabály? Kérlek add meg a nevét!",
                HumanReadableDescription = "Hiányos kifejezés",
                ExtractedRule = null
            };
        }

        // Példa minta-felismerésre (Ezt később lecserélheted OpenAI / LLM API hívásra)
        if (text.Contains("éjszakai") && text.Contains("legfeljebb"))
        {
            return new ParseRuleResponseDto
            {
                NeedsClarification = false,
                HumanReadableDescription = "Egymást követő éjszakai műszakok maximális száma: 3 nap (Kemény korlátozás)",
                ExtractedRule = new CreateRuleDto
                {
                    DepartmentId = dto.DepartmentId,
                    TypeCode = "MAX_CONSECUTIVE_NIGHTS",
                    Scope = "Global",
                    IsHard = true,
                    Weight = 0,
                    ParametersJson = JsonSerializer.Serialize(new { max = 3 })
                }
            };
        }

        // Fallback / Alapértelmezett értelmezés
        return new ParseRuleResponseDto
        {
            NeedsClarification = false,
            HumanReadableDescription = $"Értelmezett szabály: {dto.NaturalText}",
            ExtractedRule = new CreateRuleDto
            {
                DepartmentId = dto.DepartmentId,
                TypeCode = "CUSTOM_RULE",
                Scope = "Global",
                IsHard = false,
                Weight = 5,
                ParametersJson = "{}"
            }
        };
    }

    private IRuleTypeDefinition ValidateRule(CreateRuleDto dto)
    {
        var errors = new List<RuleFieldError>();
        if (dto.DepartmentId == Guid.Empty)
            errors.Add(new RuleFieldError("departmentId", "A szervezeti egység megadása kötelező."));
        var definition = _ruleTypes.Find(dto.TypeCode);
        if (definition is null)
            errors.Add(new RuleFieldError("typeCode", "Ismeretlen szabálytípus."));
        else
        {
            errors.AddRange(RuleParameterValidator.Validate(definition, dto.ParametersJson));
            if (!definition.IsConfigurable && dto.IsHard != definition.DefaultIsHard)
                errors.Add(new RuleFieldError("isHard", "Ennek a szabálytípusnak a besorolása nem módosítható."));
        }

        var scope = NormalizeScope(dto.Scope);
        if (!new[] { "global", "orgunit", "department", "employeegroup", "employee" }.Contains(scope))
            errors.Add(new RuleFieldError("scope", "A scope értéke Global, OrgUnit, EmployeeGroup vagy Employee lehet."));
        else if (scope != "global" && (dto.ScopeRefId is null || dto.ScopeRefId == Guid.Empty))
            errors.Add(new RuleFieldError("scopeRefId", "A kiválasztott scope-hoz célazonosító szükséges."));
        if (dto.Weight < 0)
            errors.Add(new RuleFieldError("weight", "A súly nem lehet negatív."));

        if (errors.Count > 0)
            throw new RuleInputValidationException(errors);
        return definition!;
    }

    private static string NormalizeScope(string? scope) =>
        string.Concat(scope?.Where(char.IsLetterOrDigit) ?? []).ToLowerInvariant();

    private static string CanonicalScope(string scope) =>
        NormalizeScope(scope) switch
        {
            "global" => "Global",
            "orgunit" or "department" => "OrgUnit",
            "employeegroup" => "EmployeeGroup",
            "employee" => "Employee",
            _ => scope
        };
}

public sealed class RuleInputValidationException(IReadOnlyList<RuleFieldError> errors)
    : Exception("The rule input is invalid.")
{
    public IReadOnlyList<RuleFieldError> Errors { get; } = errors;
}
