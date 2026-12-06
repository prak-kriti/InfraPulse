using InfraPulse.Application.Contracts;
using InfraPulse.Application.Common;
using Microsoft.EntityFrameworkCore;

namespace InfraPulse.Application.Services;

public sealed class LookupService(IAppDbContext db)
{
    public async Task<LookupsDto> GetAsync(bool includeInactive, CancellationToken ct)
    {
        var departments = await db.Departments.AsNoTracking()
            .Where(d => includeInactive || d.IsActive).OrderBy(d => d.Name)
            .Select(d => new DepartmentDto(d.Id, d.Code, d.Name, d.IsActive)).ToListAsync(ct);
        var wards = await db.Wards.AsNoTracking()
            .Where(w => includeInactive || w.IsActive).OrderBy(w => w.Code)
            .Select(w => new WardDto(w.Id, w.Code, w.Name, w.CentroidLatitude, w.CentroidLongitude, w.IsActive)).ToListAsync(ct);
        var categories = await db.Categories.AsNoTracking()
            .Where(c => includeInactive || (c.IsActive && c.Department!.IsActive)).OrderBy(c => c.Name)
            .Select(c => new CategoryDto(c.Id, c.Name, c.DepartmentId, c.Department!.Name, c.DefaultPriority, c.IsActive)).ToListAsync(ct);
        return new LookupsDto(departments, wards, categories);
    }
}
