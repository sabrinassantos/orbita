# provider-resilience Specification

## Purpose

Define como o Gateway se comporta quando o Provedor demora ou falha: timeout por chamada, no máximo um retry com backoff, os erros canônicos devolvidos ao cliente e a garantia de que a Reserva nunca fica presa. Atende à história 3 da proposta.

## Requirements

### Requirement: Timeout por chamada ao Provedor
Atende à história 3. O Gateway SHALL limitar cada chamada ao Provedor por um timeout configurável. Estourado o tempo, SHALL devolver `504 provider_timeout`, liberar a Reserva e não tentar novamente.

#### Scenario: Provedor lento
- **GIVEN** o timeout em 200 ms e o Simulated com atraso de 2 s
- **WHEN** um pedido aceito é enviado
- **THEN** a resposta é `504` com `error.code: provider_timeout`, o Simulated registra uma chamada e a Reserva foi liberada

#### Scenario: Cancelamento do cliente não é timeout
- **WHEN** o cliente cancela o pedido
- **THEN** a chamada ao Provedor é cancelada e nenhum `provider_timeout` é registrado

### Requirement: No máximo um retry, só para falha transitória
Atende à história 3. O Gateway SHALL tentar de novo no máximo uma vez, e só se o Provedor falhar por erro de conexão, `429` ou 5xx. Antes do retry SHALL esperar um backoff configurável, respeitando `retry-after` (ou `retry-after-ms`) do Provedor até um teto configurável. Erros que não são transitórios (por exemplo, `400` ou `401` do Provedor) e o timeout SHALL NOT ser repetidos.

#### Scenario: Falha transitória e sucesso no retry
- **GIVEN** o Simulated falhando com 5xx na primeira chamada e respondendo na segunda
- **WHEN** um pedido aceito é enviado
- **THEN** a resposta é `200`, o Simulated registra duas chamadas e há uma só Reserva, liquidada pelo custo da resposta

#### Scenario: Esperar o retry-after do Provedor
- **GIVEN** o Provedor devolvendo `429` com `retry-after` de 1 s e o teto configurado em 5 s
- **WHEN** o retry ocorre
- **THEN** a segunda chamada só acontece depois de pelo menos 1 s

#### Scenario: Retry-after acima do teto
- **GIVEN** `retry-after` de 60 s e o teto em 5 s
- **WHEN** o Gateway decide o retry
- **THEN** ele espera no máximo 5 s

#### Scenario: Erro não transitório
- **GIVEN** o Provedor devolvendo um erro de requisição inválida
- **WHEN** o pedido é enviado
- **THEN** o Simulated registra uma só chamada

#### Scenario: Retry não cria segunda Reserva
- **WHEN** o pedido é repetido internamente
- **THEN** a tabela de Reservas tem exatamente uma linha do pedido

### Requirement: Esgotado o retry, o erro é canônico e distinto do orçamento
Atende à história 3. Falha após o retry SHALL virar `502 provider_error` (conexão ou 5xx), `504 provider_timeout` (tempo) ou, se o esgotamento for por `429` do Provedor, `429 provider_rate_limited` com `retry-after`. O corpo e os headers SHALL NOT trazer o formato nem a mensagem do Provedor.

#### Scenario: 5xx persistente
- **GIVEN** o Simulated falhando com 5xx nas duas chamadas
- **WHEN** um pedido aceito é enviado
- **THEN** a resposta é `502` com `error.code: provider_error`

#### Scenario: 429 persistente do Provedor
- **GIVEN** o Simulated falhando com `429` nas duas chamadas
- **WHEN** um pedido aceito é enviado
- **THEN** a resposta é `429` com `error.code: provider_rate_limited` e `retry-after`, e `x-orbita-error-code` é `provider_rate_limited`

#### Scenario: 429 persistente sem retry-after do Provedor
- **GIVEN** o Provedor devolvendo `429` nas duas chamadas, sem `retry-after`
- **WHEN** um pedido aceito é enviado
- **THEN** a resposta é `429 provider_rate_limited` e o header `retry-after` traz o teto de espera configurado, em segundos (no mínimo 1)

#### Scenario: Exceção inesperada do adaptador
- **WHEN** o adaptador lança uma exceção que não é erro canônico
- **THEN** a resposta é `502 provider_error`, sem `500`

### Requirement: A Reserva é sempre liberada em falha
Atende às histórias 2 e 3. Em todo desfecho sem Liquidação (`502`, `504`, `429 provider_rate_limited`, exceção, cancelamento), o Gateway SHALL liberar a Reserva e SHALL NOT contar gasto.

#### Scenario: Saldo intacto após falhas
- **GIVEN** o saldo de Ana e da Equipe antes do pedido
- **WHEN** o pedido falha por qualquer um dos três erros do Provedor
- **THEN** o saldo é igual ao de antes e o limite de simultâneos de Ana volta ao valor anterior

### Requirement: Resiliência vem de configuração validada
Atende à história 3. O timeout, o número de retries (no máximo 1), o backoff e o teto de espera SHALL vir de configuração, e valores inválidos (timeout menor ou igual a zero, retries acima de 1, teto negativo) SHALL impedir a inicialização.

#### Scenario: Retries acima do permitido
- **GIVEN** `MaxRetries` configurado em 2
- **WHEN** o Gateway inicia
- **THEN** a inicialização falha citando a opção
