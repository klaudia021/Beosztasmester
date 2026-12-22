using Beosztasmester.Models;
using Beosztasmester.Models.Data;
using Beosztasmester.Models.DTOs;
using Microsoft.EntityFrameworkCore;

namespace Beosztasmester.Services;

public interface IDemandsService
{
    Task<IEnumerable<DemandDto>> GetDemandsAsync(Guid departmentId, DateTime? fromDate, DateTime? toDate);
    Task<DemandDto?> GetDemandByIdAsync(Guid id);
    Task<DemandDto> CreateDemandAsync(CreateDemandDto dto);
    Task<IEnumerable<DemandDto>> BulkUpsertDemandsAsync(Guid departmentId, List<CreateDemandDto> dtos);
    Task<bool> DeleteDemandAsync(Guid id);
}

public class DemandsService : IDemandsService
{
    private readonly DataContext _dataContext;

    public DemandsService(DataContext dataContext)
    {
        _dataContext = dataContext;
    }

    public async Task<IEnumerable<DemandDto>> GetDemandsAsync(Guid departmentId, DateTime? fromDate, DateTime? toDate)
    {
        var query = _dataContext.Demands.Where(d => d.DepartmentId == departmentId);

        if (fromDate.HasValue)
        {
            query = query.Where(d => d.Date >= DateTime.SpecifyKind(fromDate.Value, DateTimeKind.Utc));
        }

        if (toDate.HasValue)
        {
            query = query.Where(d => d.Date <= DateTime.SpecifyKind(toDate.Value, DateTimeKind.Utc));
        }

        return await query
            .OrderBy(d => d.Date)
            .ThenBy(d => d.ShiftType.StartTime)
            .Select(d => new DemandDto
            {
                Id = d.Id,
                DepartmentId = d.DepartmentId,
                Date = d.Date,
                ShiftTypeId = d.ShiftTypeId,
                ShiftTypeCode = d.ShiftType.Code,
                RequiredSkillId = d.CompetencyId,
                RequiredSkillCode = d.Competency != null ? d.Competency.Code : null,
                RequiredSkillName = d.Competency != null ? d.Competency.Name : null,
                MinEmployees = d.MinHeadcount,
                MaxEmployees = d.MaxHeadcount
            }).ToListAsync();
    }

    public async Task<DemandDto?> GetDemandByIdAsync(Guid id)
    {
        var d = await _dataContext.Demands
            .Include(item => item.ShiftType)
            .Include(item => item.Competency)
            .FirstOrDefaultAsync(item => item.Id == id);
        if (d == null) return null;

        return ToDto(d);
    }

    public async Task<DemandDto> CreateDemandAsync(CreateDemandDto dto)
    {
        var demand = new Demand
        {
            DepartmentId = dto.DepartmentId,
            Date = DateTime.SpecifyKind(dto.Date, DateTimeKind.Utc),
            ShiftTypeId = dto.ShiftTypeId,
            CompetencyId = dto.RequiredSkillId,
            MinHeadcount = dto.MinEmployees,
            MaxHeadcount = dto.MaxEmployees
        };

        _dataContext.Demands.Add(demand);
        await _dataContext.SaveChangesAsync();

        var shiftType = await _dataContext.ShiftTypes
            .FirstOrDefaultAsync(item => item.Id == demand.ShiftTypeId);
        if (shiftType is not null) demand.ShiftType = shiftType;
        demand.Competency = demand.CompetencyId is Guid skillId
            ? await _dataContext.Competencies.FirstOrDefaultAsync(item => item.Id == skillId)
            : null;
        return ToDto(demand);
    }

    /// <summary>
    /// Tömeges igényfrissítés/hozzáadás (pénztáros/műszak mátrixos tervezőfelülethez)
    /// </summary>
    public async Task<IEnumerable<DemandDto>> BulkUpsertDemandsAsync(Guid departmentId, List<CreateDemandDto> dtos)
    {
        var resultList = new List<DemandDto>();
        var shiftCodes = await _dataContext.ShiftTypes
            .Where(item => item.DepartmentId == departmentId)
            .ToDictionaryAsync(item => item.Id, item => item.Code);
        var competencies = await _dataContext.Competencies
            .ToDictionaryAsync(item => item.Id, item => new { item.Code, item.Name });

        DemandDto Map(Demand demand)
        {
            string? skillCode = null;
            string? skillName = null;
            if (demand.CompetencyId is Guid skillId &&
                competencies.TryGetValue(skillId, out var competency))
            {
                skillCode = competency.Code;
                skillName = competency.Name;
            }

            return new DemandDto
            {
                Id = demand.Id,
                DepartmentId = demand.DepartmentId,
                Date = demand.Date,
                ShiftTypeId = demand.ShiftTypeId,
                ShiftTypeCode = shiftCodes.GetValueOrDefault(demand.ShiftTypeId),
                RequiredSkillId = demand.CompetencyId,
                RequiredSkillCode = skillCode,
                RequiredSkillName = skillName,
                MinEmployees = demand.MinHeadcount,
                MaxEmployees = demand.MaxHeadcount
            };
        }

        foreach (var dto in dtos)
        {
            var dateUtc = DateTime.SpecifyKind(dto.Date, DateTimeKind.Utc);

            var existing = await _dataContext.Demands
                .FirstOrDefaultAsync(d => d.DepartmentId == departmentId
                                       && d.Date.Date == dateUtc.Date
                                       && d.ShiftTypeId == dto.ShiftTypeId
                                       && d.CompetencyId == dto.RequiredSkillId);

            if (existing != null)
            {
                existing.MinHeadcount = dto.MinEmployees;
                existing.MaxHeadcount = dto.MaxEmployees;
                resultList.Add(Map(existing));
            }
            else
            {
                var newDemand = new Demand
                {
                    DepartmentId = departmentId,
                    Date = dateUtc,
                    ShiftTypeId = dto.ShiftTypeId,
                    CompetencyId = dto.RequiredSkillId,
                    MinHeadcount = dto.MinEmployees,
                    MaxHeadcount = dto.MaxEmployees
                };

                _dataContext.Demands.Add(newDemand);
                resultList.Add(Map(newDemand));
            }
        }

        await _dataContext.SaveChangesAsync();
        return resultList;
    }

    private static DemandDto ToDto(Demand d) => new()
    {
        Id = d.Id,
        DepartmentId = d.DepartmentId,
        Date = d.Date,
        ShiftTypeId = d.ShiftTypeId,
        ShiftTypeCode = d.ShiftType?.Code,
        RequiredSkillId = d.CompetencyId,
        RequiredSkillCode = d.Competency?.Code,
        RequiredSkillName = d.Competency?.Name,
        MinEmployees = d.MinHeadcount,
        MaxEmployees = d.MaxHeadcount
    };

    public async Task<bool> DeleteDemandAsync(Guid id)
    {
        var demand = await _dataContext.Demands.FirstOrDefaultAsync(item => item.Id == id);
        if (demand == null) return false;

        demand.DeletedAtUtc = DateTime.UtcNow;
        await _dataContext.SaveChangesAsync();
        return true;
    }
}