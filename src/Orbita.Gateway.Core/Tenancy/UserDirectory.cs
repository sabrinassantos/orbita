namespace Orbita.Gateway.Core.Tenancy;

/// <summary>Equipe com o Teto da equipe (USD por mês). Valores do banco; quem aplica o teto é o orçamento.</summary>
public sealed record TeamInfo(Guid Id, string Name, decimal MonthlyCapUsd);

/// <summary>Plano com a Cota mensal (USD) e os Aliases de modelo permitidos.</summary>
public sealed record PlanInfo(Guid Id, string Code, decimal MonthlyQuotaUsd, IReadOnlyList<string> AllowedAliases);

/// <summary>Usuário resolvido pelo <c>sub</c> do token, com Equipe e Plano vindos do banco.</summary>
public sealed record UserInfo(string Sub, string TenantId, string DisplayName, TeamInfo Team, PlanInfo Plan);

/// <summary>Costura de leitura: dado o tenant do token e o <c>sub</c>, devolve o Usuário, a Equipe e o Plano.</summary>
public interface IUserDirectory
{
    /// <returns>O usuário, ou <c>null</c> se o <paramref name="sub"/> não existir neste tenant.</returns>
    Task<UserInfo?> FindAsync(string tenantId, string sub, CancellationToken cancellationToken = default);
}
