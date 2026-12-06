using InfraPulse.Application.Common;
using InfraPulse.Domain;
using Microsoft.EntityFrameworkCore;

namespace InfraPulse.Infrastructure.Persistence;

/// <summary>Uses a SQL Server SEQUENCE so numbers are unique and gap-tolerant under concurrency, without table locks.</summary>
public sealed class ComplaintNumberGenerator(AppDbContext db) : IComplaintNumberGenerator
{
    public async Task<string> NextAsync(DateTimeOffset now, CancellationToken ct)
    {
        // NEXT VALUE FOR cannot be composed into a sub-query, so materialise the raw result directly.
        const string sql = "SELECT NEXT VALUE FOR dbo." + AppDbContext.ComplaintNumberSequence + " AS [Value]";
        var values = await db.Database.SqlQueryRaw<long>(sql).ToListAsync(ct);
        return ComplaintNumber.Format(now.Year, values[0]);
    }
}
