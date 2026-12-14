# Spec Delta

## MODIFIED Requirements

### Requirement: Pedido válido devolve resposta no formato Anthropic
Atende às histórias 1 e 6 (e à história 1 da change `gateway-audit-pii`). O Gateway SHALL aceitar `POST /v1/messages` de um Usuário autenticado e provisionado, com um Alias de modelo permitido pelo seu Plano, e devolver `200` no formato de mensagem da Anthropic, com o texto do modelo (com os tokens do Mascaramento já trocados pelos valores originais), o uso de tokens e o header `x-orbita-request-id`.

#### Scenario: Pedido simples com o Simulated
- **GIVEN** Ana, com Plano básico, e o alias `orbita-economico` apontando para o Simulated
- **WHEN** ela envia `POST /v1/messages` com `model: orbita-economico` e uma mensagem de texto
- **THEN** a resposta é `200` com `type: message`, `role: assistant`, conteúdo de texto, `usage.input_tokens` e `usage.output_tokens`, e o header `x-orbita-request-id`

#### Scenario: Cada pedido recebe um request_id próprio
- **WHEN** dois pedidos válidos são enviados em sequência
- **THEN** os valores de `x-orbita-request-id` são diferentes

#### Scenario: Dados pessoais voltam na resposta
- **GIVEN** o Simulated configurado para repetir o prompt
- **WHEN** Ana envia um texto com um CPF e um e-mail
- **THEN** a resposta `200` traz os dois valores originais e o `usage.input_tokens` é o que o Provedor contou sobre o texto mascarado

## ADDED Requirements

### Requirement: Falha da auditoria vira 503 audit_unavailable
Atende à história 5 da change `gateway-audit-pii`. O núcleo SHALL expor o erro canônico `audit_unavailable` (`503`), e a borda Anthropic SHALL traduzi-lo com `error.type` `api_error`, `error.code` `audit_unavailable`, o `request_id` e o header `x-orbita-error-code`, sem texto do Provedor nem do banco. O `503` SHALL substituir o desfecho original só no Pedido bloqueado (`400`, `403`, `429` de limites e de orçamento), em que o Provedor não foi chamado, conforme a capacidade `audit-trail`; o `200` e o erro do Provedor mantêm o desfecho original.

#### Scenario: Formato do erro
- **GIVEN** uma falha injetada na gravação da auditoria
- **WHEN** Ana envia um pedido que seria recusado com `400 unknown_model`
- **THEN** a resposta é `503` com `error.code: audit_unavailable`, o `request_id` e `x-orbita-error-code: audit_unavailable`, sem mensagem do banco

#### Scenario: O pedido atendido não vira 503
- **GIVEN** a gravação da auditoria falhando em todas as tentativas
- **WHEN** um pedido válido é atendido pelo Simulated
- **THEN** a resposta é `200`

#### Scenario: O erro do Provedor não vira 503
- **GIVEN** a gravação da auditoria falhando em todas as tentativas e o Simulated falhando com `provider_timeout`
- **WHEN** o pedido é enviado
- **THEN** a resposta é `504 provider_timeout`
