using System.Text.Json.Serialization;

namespace Orbita.Gateway.Api.Anthropic;

// Contrato público do Gateway (formato da API da Anthropic), com nome e ordem dos campos fixos: o SDK oficial lê estes JSONs.

public sealed record ContentBlock(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("text")] string Text);

public sealed record UsageTokens(
    [property: JsonPropertyName("input_tokens")] long InputTokens,
    [property: JsonPropertyName("output_tokens")] long OutputTokens);

/// <summary>Resposta de <c>POST /v1/messages</c>.</summary>
public sealed record MessageResponse(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("role")] string Role,
    [property: JsonPropertyName("model")] string Model,
    [property: JsonPropertyName("content")] IReadOnlyList<ContentBlock> Content,
    [property: JsonPropertyName("stop_reason")] string StopReason,
    [property: JsonPropertyName("stop_sequence")] string? StopSequence,
    [property: JsonPropertyName("usage")] UsageTokens Usage);

public sealed record ModelEntry(
    [property: JsonPropertyName("type")] string Type,
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("display_name")] string DisplayName,
    [property: JsonPropertyName("created_at")] string CreatedAt);

/// <summary>Resposta de <c>GET /v1/models</c>.</summary>
public sealed record ModelsResponse(
    [property: JsonPropertyName("data")] IReadOnlyList<ModelEntry> Data,
    [property: JsonPropertyName("has_more")] bool HasMore,
    [property: JsonPropertyName("first_id")] string? FirstId,
    [property: JsonPropertyName("last_id")] string? LastId);

public sealed record UsagePeriod(
    [property: JsonPropertyName("start")] string Start,
    [property: JsonPropertyName("end")] string End);

public sealed record LimitUsageDto(
    [property: JsonPropertyName("spent_usd")] decimal SpentUsd,
    [property: JsonPropertyName("reserved_usd")] decimal ReservedUsd,
    [property: JsonPropertyName("limit_usd")] decimal LimitUsd,
    [property: JsonPropertyName("percent")] int Percent);

/// <summary>Resposta de <c>GET /v1/usage</c>: o medidor de consumo do Office e do Dev.</summary>
public sealed record UsageResponse(
    [property: JsonPropertyName("period")] UsagePeriod Period,
    [property: JsonPropertyName("quota")] LimitUsageDto Quota,
    [property: JsonPropertyName("team_cap")] LimitUsageDto TeamCap);
