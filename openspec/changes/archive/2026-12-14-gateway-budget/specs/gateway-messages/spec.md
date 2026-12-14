# Spec Delta

## MODIFIED Requirements

### Requirement: Falha do Provedor vira erro canônico
Atende às histórias 1 e 6. Um erro do adaptador do Provedor SHALL chegar ao cliente como erro canônico (`provider_error`, `provider_timeout`, `provider_rate_limited`), nunca como `500` nem no formato do Provedor. Timeout, retry, `provider_rate_limited` e a liberação da Reserva ficam definidos na capacidade `provider-resilience`.

#### Scenario: Timeout do Provedor
- **GIVEN** o Simulated configurado para falhar com `provider_timeout`
- **WHEN** um pedido válido é enviado
- **THEN** a resposta é `504` com `error.code: provider_timeout`

#### Scenario: Exceção inesperada do adaptador
- **WHEN** o adaptador lança uma exceção que não é erro canônico
- **THEN** a resposta é `502` com `error.code: provider_error`

#### Scenario: Limite do Provedor
- **GIVEN** o Simulated configurado para falhar com `provider_rate_limited` em toda chamada
- **WHEN** um pedido válido é enviado
- **THEN** a resposta é `429` com `error.code: provider_rate_limited` e o header `retry-after`
