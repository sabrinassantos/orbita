namespace Orbita.Gateway.Core.Features;

/// <summary>
/// Flags do MVA. O nome do membro é o nome da flag na seção <c>FeatureManagement</c> da configuração.
/// Ambas vêm ligadas por padrão.
/// </summary>
public enum Feature
{
    /// <summary>Ligada: estouro do limite devolve <c>429 budget_exceeded</c>. Desligada: o pedido segue só com o aviso.</summary>
    BudgetBlocking,

    /// <summary>Ligada: segredos de código são mascarados. Desligada: só CPF e e-mail (a PII nunca é opcional).</summary>
    SecretMasking,
}
