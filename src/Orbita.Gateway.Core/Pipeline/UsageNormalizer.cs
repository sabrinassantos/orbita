using Microsoft.Extensions.AI;
using Orbita.Gateway.Core.Costing;

namespace Orbita.Gateway.Core.Pipeline;

/// <summary>Uso de tokens no vocabulário do IChatClient, aceitando provedores que o reportam em contadores extras.</summary>
public static class UsageNormalizer
{
    public static TokenUsage Normalize(UsageDetails? usage)
    {
        if (usage is null) return new TokenUsage(0, 0);
        long Extra(string key) => usage.AdditionalCounts is not null && usage.AdditionalCounts.TryGetValue(key, out var v) ? v : 0;
        return new TokenUsage(
            usage.InputTokenCount ?? Extra("prompt_tokens"),
            usage.OutputTokenCount ?? Extra("completion_tokens"),
            Extra("cache_read_input_tokens") + Extra("cache_creation_input_tokens"));
    }
}
