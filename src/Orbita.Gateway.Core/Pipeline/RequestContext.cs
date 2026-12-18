using Microsoft.Extensions.AI;
using Orbita.Gateway.Core.Budget;
using Orbita.Gateway.Core.Catalog;
using Orbita.Gateway.Core.Costing;
using Orbita.Gateway.Core.Masking;
using Orbita.Gateway.Core.Routing;
using Orbita.Gateway.Core.Telemetry;
using Orbita.Gateway.Core.Tenancy;

namespace Orbita.Gateway.Core.Pipeline;

/// <summary>A Reserva de um Pedido: a referência, o valor reservado e o aviso de consumo que foi junto. Nasce inteira, num só passo.</summary>
public sealed record BudgetHold(ReservationRef Reservation, decimal ReservedUsd, BudgetWarning? Warning);

public sealed class RequestContext(string requestId, Caller caller, MessageRequest request)
{
    public string RequestId { get; } = requestId;
    public Caller Caller { get; } = caller;
    public MessageRequest Request { get; } = request;

    public UserInfo? User { get; set; }
    /// <summary>
    /// O alias pedido, só depois de reconhecido (<c>orbita-auto</c> ou um alias do Catálogo). O campo <c>model</c> do cliente é texto livre:
    /// telemetria e log usam este valor, nunca o texto cru, para que um <c>model</c> com conteúdo não vaze (ver <see cref="TelemetryLabels.UnknownAlias"/>).
    /// </summary>
    public string? RequestedAlias { get; set; }

    public ModelDefinition? Model { get; set; }
    public RouteDecision? Route { get; set; }
    public int? EstimatedInputTokens { get; set; }
    public ChatResponse? Response { get; set; }
    public TokenUsage? Usage { get; set; }
    public decimal? Cost { get; set; }

    /// <summary>Reserva de orçamento do pedido (referência, valor e aviso), até ser liquidada ou liberada. Nula enquanto nada foi reservado.</summary>
    public BudgetHold? Budget { get; set; }

    /// <summary>A Liquidação (ou liberação) e a linha de auditoria não foram gravadas (falham juntas): o custo não entra no gasto e a Reserva vence sozinha.</summary>
    public bool AuditNotRecorded { get; set; }

    /// <summary>Mapa de tokens do Mascaramento deste Pedido (só em memória, nunca persistido).</summary>
    public MaskSession? Masking { get; set; }

    /// <summary>Instante em que o Gateway recebeu o Pedido (UTC); vai para o <c>timestamp</c> da auditoria.</summary>
    public DateTimeOffset? ReceivedAt { get; set; }
}
