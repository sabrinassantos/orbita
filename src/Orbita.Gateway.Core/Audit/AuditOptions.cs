namespace Orbita.Gateway.Core.Audit;

/// <summary>Opções <c>Orbita:Audit</c>.</summary>
public sealed class AuditOptions
{
    public const string Section = "Orbita:Audit";

    /// <summary>Pausa entre a primeira gravação que falhou e a segunda tentativa (só Pedido que chamou o Provedor).</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(50);

    public IReadOnlyList<string> Validate() =>
        RetryDelay < TimeSpan.Zero ? [$"{Section}:RetryDelay não pode ser negativo."] : [];
}
