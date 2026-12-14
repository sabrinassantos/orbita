# gateway-messages Specification

## Purpose

Define o `POST /v1/messages` do Gateway no formato da API da Anthropic, sem streaming: como o Pedido de um Usuário vira uma chamada a um Provedor atrás de um Alias de modelo, e como os erros são devolvidos. Atende às histórias 1 e 6 da proposta.

## Requirements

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

### Requirement: Alias desconhecido é recusado antes do Provedor
Atende à história 1. Se o campo `model` não for um Alias de modelo do Catálogo, o Gateway SHALL devolver `400 unknown_model` sem chamar nenhum Provedor.

#### Scenario: Nome de modelo do provedor no lugar do alias
- **WHEN** o pedido traz `model: claude-haiku-5-5`
- **THEN** a resposta é `400` com `error.code: unknown_model` e o Simulated registra zero chamadas

### Requirement: Alias fora do Plano é recusado
Atende à história 1. Se o alias existir no Catálogo mas não estiver nos Aliases permitidos pelo Plano do Usuário, o Gateway SHALL devolver `403 alias_not_allowed` sem chamar o Provedor.

#### Scenario: Plano básico pede o alias premium
- **GIVEN** Ana, com Plano básico que não inclui `orbita-premium`
- **WHEN** ela envia um pedido com `model: orbita-premium`
- **THEN** a resposta é `403` com `error.code: alias_not_allowed` e o Simulated registra zero chamadas

#### Scenario: Plano premium usa o alias premium
- **GIVEN** Bruno, com Plano premium
- **WHEN** ele envia um pedido com `model: orbita-premium`
- **THEN** a resposta é `200`

### Requirement: Streaming é recusado
Atende à história 1. O Gateway SHALL recusar `stream: true` com `400 streaming_not_supported`, logo depois da autenticação e da resolução do Usuário e antes de validar alias ou Plano.

#### Scenario: Pedido com stream verdadeiro
- **WHEN** um Usuário autenticado envia `stream: true` com um alias qualquer, inclusive inexistente
- **THEN** a resposta é `400` com `error.code: streaming_not_supported` e nenhum Provedor é chamado

#### Scenario: Pedido sem autenticação com stream verdadeiro
- **WHEN** um pedido sem token envia `stream: true`
- **THEN** a resposta é `401`, e não `400`

### Requirement: Corpo inválido ou não suportado é recusado
Atende à história 1. O Gateway SHALL recusar com `400 invalid_request` o corpo malformado, com UTF-8 inválido ou sem `model`, `messages` ou `max_tokens`, e com `400 unsupported_content` o pedido com bloco que não seja texto, sem chamar o Provedor e sem descartar o bloco em silêncio.

#### Scenario: Corpo malformado ou com codificação inválida
- **WHEN** o corpo não é JSON válido, não é UTF-8 ou não traz `max_tokens`
- **THEN** a resposta é `400` com `error.code: invalid_request` (nunca `500`) e o Provedor não é chamado

#### Scenario: Bloco de imagem
- **WHEN** uma mensagem traz um bloco de tipo diferente de `text`
- **THEN** a resposta é `400` com `error.code: unsupported_content` e o Provedor não é chamado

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

### Requirement: Erro canônico no núcleo, traduzido na borda
Atende às histórias 1 e 6. O núcleo SHALL conhecer apenas status e código estável do erro. Uma única função de borda SHALL converter para o formato de erro da Anthropic, com `error.type`, `error.code`, `request_id` e o header `x-orbita-error-code`.

#### Scenario: Formato do erro
- **WHEN** qualquer pedido termina em erro (`400`, `401`, `403`, `503`)
- **THEN** o corpo traz `type: error`, `error.type`, `error.code` e `request_id`, e o header `x-orbita-error-code` repete o código

#### Scenario: Teste depende do código, não do texto
- **WHEN** a mensagem textual de um erro muda
- **THEN** nenhum teste de contrato da API falha, porque todos comparam `error.code`

### Requirement: O núcleo não conhece nenhum Provedor
Atende à história 6. O pipeline SHALL falar com o Provedor apenas por `IChatClient`, escolhido pelo Catálogo. O motivo de término e o uso de tokens SHALL ser normalizados no vocabulário do `IChatClient`, e só a borda do formato Anthropic os converte para `stop_reason` e `usage`.

#### Scenario: Provedor com vocabulário diferente
- **GIVEN** o Simulated configurado para terminar com motivo `length` e reportar uso em campos próprios
- **WHEN** um pedido válido é enviado
- **THEN** a resposta traz `stop_reason: max_tokens` e `usage` com os totais corretos

#### Scenario: Troca de provedor por configuração
- **GIVEN** dois catálogos de teste, `simulado-como-anthropic` e `simulado-como-openai`
- **WHEN** a mesma suíte de integração roda com cada um
- **THEN** o status, o código de erro e o conteúdo das respostas são os mesmos

#### Scenario: Teste de arquitetura
- **WHEN** o teste de arquitetura roda
- **THEN** ele falha se `Orbita.Gateway.Core` referenciar `Anthropic`, `OpenAI`, EF Core, Npgsql ou qualquer `Orbita.Providers.*`

### Requirement: O Simulated é determinístico
Atende à história 6. O adaptador Simulated SHALL devolver, para a mesma entrada, a mesma saída e o mesmo uso de tokens, sem rede e sem chave, e SHALL permitir simular erro, atraso e vocabulário de outro provedor por configuração do teste.

#### Scenario: Mesma entrada, mesma saída
- **WHEN** o mesmo pedido é enviado duas vezes
- **THEN** o texto e o uso de tokens das duas respostas são idênticos

### Requirement: O Gateway não guarda estado entre pedidos
Atende à história 6. O Gateway SHALL tratar cada Pedido sem depender de contador, cache ou variável em memória deixados por outro Pedido.

#### Scenario: Duas instâncias em sequência
- **WHEN** o mesmo pedido é atendido por duas instâncias do Gateway apontando para o mesmo banco
- **THEN** as respostas são equivalentes e nenhuma instância precisa ter visto o pedido anterior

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
