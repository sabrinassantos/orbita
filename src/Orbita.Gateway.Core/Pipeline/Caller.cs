namespace Orbita.Gateway.Core.Pipeline;

/// <summary>Quem chama, vindo só do token assinado. A Frente é nula quando o <c>azp</c> não está na tabela.</summary>
public sealed record Caller(string TenantId, string Sub, string? Frente);
