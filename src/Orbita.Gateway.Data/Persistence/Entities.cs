namespace Orbita.Gateway.Data.Persistence;

public sealed class TenantEntity
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
}

public sealed class PlanEntity
{
    public string TenantId { get; set; } = "";
    public Guid Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal MonthlyQuotaUsd { get; set; }
    public string[] AllowedAliases { get; set; } = [];
}

public sealed class TeamEntity
{
    public string TenantId { get; set; } = "";
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public decimal MonthlyCapUsd { get; set; }
}

public sealed class UserEntity
{
    public string Sub { get; set; } = "";
    public string TenantId { get; set; } = "";
    public Guid TeamId { get; set; }
    public Guid PlanId { get; set; }
    public string DisplayName { get; set; } = "";
}
