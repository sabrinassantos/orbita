using Microsoft.EntityFrameworkCore;

namespace Orbita.Gateway.Data.Persistence;

/// <summary>
/// Só consulta e grava; o esquema vem das migrations em db/migrations (Flyway).
/// Só deve ser obtido pelo <see cref="TenantScopedDbContextFactory"/>.
/// </summary>
public sealed class OrbitaDbContext(DbContextOptions<OrbitaDbContext> options) : DbContext(options)
{
    public DbSet<TenantEntity> Tenants => Set<TenantEntity>();
    public DbSet<PlanEntity> Plans => Set<PlanEntity>();
    public DbSet<TeamEntity> Teams => Set<TeamEntity>();
    public DbSet<UserEntity> Users => Set<UserEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<TenantEntity>(e =>
        {
            e.ToTable("tenants");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Name).HasColumnName("name");
        });
        modelBuilder.Entity<PlanEntity>(e =>
        {
            e.ToTable("plans");
            e.HasKey(x => new { x.TenantId, x.Id });
            e.Property(x => x.TenantId).HasColumnName("tenant_id");
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Code).HasColumnName("code");
            e.Property(x => x.Name).HasColumnName("name");
            e.Property(x => x.MonthlyQuotaUsd).HasColumnName("monthly_quota_usd");
            e.Property(x => x.AllowedAliases).HasColumnName("allowed_aliases");
        });
        modelBuilder.Entity<TeamEntity>(e =>
        {
            e.ToTable("teams");
            e.HasKey(x => new { x.TenantId, x.Id });
            e.Property(x => x.TenantId).HasColumnName("tenant_id");
            e.Property(x => x.Id).HasColumnName("id");
            e.Property(x => x.Name).HasColumnName("name");
            e.Property(x => x.MonthlyCapUsd).HasColumnName("monthly_cap_usd");
        });
        modelBuilder.Entity<UserEntity>(e =>
        {
            e.ToTable("users");
            e.HasKey(x => x.Sub);
            e.Property(x => x.Sub).HasColumnName("sub");
            e.Property(x => x.TenantId).HasColumnName("tenant_id");
            e.Property(x => x.TeamId).HasColumnName("team_id");
            e.Property(x => x.PlanId).HasColumnName("plan_id");
            e.Property(x => x.DisplayName).HasColumnName("display_name");
        });
    }
}
