namespace Orbita.Dev.Cli;

/// <summary>Código canônico do Gateway para mensagem em pt-BR. Nunca imprime o corpo do erro (pode ecoar conteúdo).</summary>
public static class GatewayErrors
{
    private static readonly Dictionary<string, string> Messages = new()
    {
        ["budget_exceeded"] = "O orçamento acabou: a Cota do seu Plano ou o Teto da sua Equipe não comporta este Pedido. Veja `orbita usage`.",
        ["rate_limited"] = "Muitos Pedidos por minuto. Aguarde um pouco e tente de novo.",
        ["concurrency_limit_exceeded"] = "Você já tem Pedidos demais em andamento. Espere um terminar e tente de novo.",
        ["context_too_large"] = "O diff e os arquivos de contexto passam do limite de entrada do modelo. Reduza os arquivos de --context ou o diff.",
        ["alias_not_allowed"] = "O seu Plano não permite o Alias de modelo pedido pelo Agente. Use um Agente com model orbita-auto ou orbita-economico.",
        ["user_not_provisioned"] = "Seu Usuário não está cadastrado neste Tenant. Peça ao administrador do Tenant.",
        ["provider_rate_limited"] = "O provedor do modelo está limitando pedidos agora. Tente de novo em instantes.",
        ["provider_error"] = "O provedor do modelo falhou. Tente de novo.",
        ["provider_timeout"] = "O provedor do modelo não respondeu a tempo. Tente de novo.",
        ["audit_unavailable"] = "O Gateway não conseguiu registrar a auditoria e recusou o Pedido. Tente de novo.",
        ["unauthenticated"] = "Token ausente, inválido ou expirado.",
    };

    public static bool IsKnown(string code) => Messages.ContainsKey(code);
    public static IEnumerable<string> KnownCodes => Messages.Keys;

    public static string Describe(GatewayRefusedException ex)
    {
        var text = Messages.TryGetValue(ex.Code, out var known)
            ? known
            : $"O Gateway recusou o Pedido ({ex.Status} {ex.Code}).";
        if (ex.RetryAfter is { Length: > 0 } wait) text += $" Espere {wait} s (retry-after).";
        return ex.RequestId is null ? text : $"{text} request_id: {ex.RequestId}";
    }
}
