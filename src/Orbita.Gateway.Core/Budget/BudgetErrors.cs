using Orbita.Gateway.Core.Errors;

namespace Orbita.Gateway.Core.Budget;

/// <summary>Erros canônicos do orçamento. Ficam em <c>Budget</c> para <c>Errors</c> não depender do orçamento (sem ciclo entre as pastas).</summary>
public static class BudgetErrors
{
    public static CanonicalError Exceeded(BudgetLimit limit) =>
        new(429, ErrorCodes.BudgetExceeded, BudgetLimitNames.Message(limit), Limit: BudgetLimitNames.Of(limit));
}
