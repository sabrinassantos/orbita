using Microsoft.EntityFrameworkCore;
using Orbita.Gateway.Core.Tenancy;

namespace Orbita.Gateway.Data.Persistence;

/// <summary>Resolve o Usuário, a Equipe e o Plano sob o RLS do tenant do token.</summary>
public sealed class UserDirectory(TenantScopedDbContextFactory factory) : IUserDirectory
{
    public async Task<UserInfo?> FindAsync(string tenantId, string sub, CancellationToken cancellationToken = default)
    {
        await using var scope = await factory.BeginAsync(tenantId, cancellationToken);

        var row = await (
            from u in scope.Db.Users.AsNoTracking()
            where u.Sub == sub
            join t in scope.Db.Teams.AsNoTracking() on new { u.TenantId, Id = u.TeamId } equals new { t.TenantId, t.Id }
            join p in scope.Db.Plans.AsNoTracking() on new { u.TenantId, Id = u.PlanId } equals new { p.TenantId, p.Id }
            select new { u, t, p }
        ).SingleOrDefaultAsync(cancellationToken);

        if (row is null || row.u.TenantId != tenantId) return null;

        return new UserInfo(
            row.u.Sub, row.u.TenantId, row.u.DisplayName,
            new TeamInfo(row.t.Id, row.t.Name, row.t.MonthlyCapUsd),
            new PlanInfo(row.p.Id, row.p.Code, row.p.MonthlyQuotaUsd, row.p.AllowedAliases));
    }
}
