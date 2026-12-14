# sdk-contract Specification

## Purpose

Define o **contrato de compatibilidade** do Gateway com o SDK oficial da Anthropic para C#: o que o SDK precisa ver em `/v1/messages`, `/v1/models` e nos erros, e como o teste de contrato o garante. Atende às histórias 1 a 4 da proposta.

## Requirements

### Requirement: O contrato é testado só pelo SDK oficial
Atende à história 4. O teste de contrato SHALL falar com o Gateway exclusivamente por um `AnthropicClient` do SDK oficial (pacote `Anthropic`, mesma versão do adaptador), apontado para o Gateway real do `GatewayFactory` com o Simulated e sem chave de provedor. Nenhum cenário do contrato SHALL montar JSON à mão. A divergência entre o que o SDK espera e o que o Gateway devolve SHALL ser corrigida no Gateway e na spec do endpoint, nunca contornada no teste.

#### Scenario: Teste roda sem chave e sem rede externa
- **WHEN** `docker compose --profile tests run --rm --build tests` roda
- **THEN** os testes de contrato executam contra o Simulated, sem `ANTHROPIC_API_KEY`, e passam

#### Scenario: Versão do SDK fixa
- **WHEN** o pacote `Anthropic` do projeto de testes é comparado ao do adaptador
- **THEN** as versões são iguais, e subir uma delas sem a outra faz o teste de contrato apontar a divergência

### Requirement: Mensagem desserializada pelo SDK
Atende à história 1. O `POST /v1/messages` de um Usuário autenticado, com alias permitido e sem streaming, SHALL devolver uma resposta que o SDK desserializa em `Message` completo: `Id` não vazio, `Type` de mensagem, `Role` `assistant`, `Model`, ao menos um bloco de `Content` de texto, `StopReason` válido e `Usage` com `InputTokens` e `OutputTokens`.

#### Scenario: Pedido simples pelo SDK
- **GIVEN** Ana, com Plano básico, e o Simulated com resposta fixa
- **WHEN** o SDK chama `Messages.Create` com `orbita-economico`, `MaxTokens` e uma mensagem de texto
- **THEN** o SDK devolve `Message` com o texto do Simulated, `StopReason` `end_turn` e `Usage` igual ao contado pelo Simulated

#### Scenario: Motivo de término normalizado
- **GIVEN** o Simulated configurado para terminar com motivo `length`
- **WHEN** o SDK chama `Messages.Create`
- **THEN** o `StopReason` desserializado é `max_tokens`

#### Scenario: O request_id chega ao cliente
- **WHEN** o SDK recebe uma resposta `200` ou um erro
- **THEN** o header `x-orbita-request-id` está presente na resposta bruta do SDK, e é diferente a cada pedido

### Requirement: Os dois caminhos de autenticação funcionam no SDK
Atende à história 1. O Gateway SHALL aceitar o mesmo token em `x-api-key` (`ApiKey` do SDK) e em `Authorization: Bearer` (`AuthToken`), e SHALL aceitar o `azp` que não está na tabela de Frentes, sem Frente. O Gateway SHALL tolerar os headers que o SDK envia (`anthropic-version`, `x-stainless-*`, inclusive `x-stainless-retry-count`) sem recusar nem ignorar o pedido.

#### Scenario: Token em ApiKey
- **WHEN** o SDK é criado com `ApiKey` igual ao token de Ana e chama `Messages.Create`
- **THEN** o pedido é atendido como Ana

#### Scenario: Token em AuthToken
- **WHEN** o SDK é criado com `AuthToken` igual ao token de Ana e chama `Messages.Create`
- **THEN** o pedido é atendido como Ana

#### Scenario: Azp fora da tabela de Frentes
- **GIVEN** um token com `client_id` `anthropic-sdk`, que não está na tabela
- **WHEN** o SDK chama `Messages.Create`
- **THEN** o pedido é atendido e a linha de auditoria tem Frente nula

#### Scenario: Sem token
- **WHEN** o SDK é criado sem credencial válida e chama `Messages.Create`
- **THEN** o SDK lança a exceção de autenticação (`401`) com `error.code` legível

### Requirement: Modelos listados pelo SDK respeitam o Plano
Atende à história 2. O `GET /v1/models` SHALL devolver uma lista que o SDK desserializa (`Models.List`), com `Id`, `DisplayName`, `CreatedAt` e `Type` (`model`) preenchidos em cada item, contendo só os aliases do Plano do Usuário mais `orbita-auto`. Um Usuário de um Tenant SHALL NOT ver dado de outro Tenant.

#### Scenario: Plano básico
- **WHEN** o SDK de Ana chama `Models.List`
- **THEN** os `Id` são `orbita-auto` e `orbita-economico`, e não `orbita-premium`

#### Scenario: Plano premium
- **WHEN** o SDK de Bruno chama `Models.List`
- **THEN** os `Id` são `orbita-auto`, `orbita-economico` e `orbita-premium`

#### Scenario: Isolamento entre tenants
- **GIVEN** um Tenant temporário com Plano que permite só `orbita-premium` e Ana (`vertice`), cujo Plano permite só `orbita-economico`
- **WHEN** o SDK de cada um chama `Models.List`
- **THEN** a lista do Tenant temporário não inclui `orbita-economico`, a de Ana não inclui `orbita-premium`, e mudar o Plano de um Tenant no banco muda só a lista dele, sem novo token

### Requirement: Erros chegam ao SDK como exceção tipada com código estável
Atende à história 3. Todo erro canônico do Gateway SHALL chegar ao SDK como a exceção tipada do seu status (`400`, `401`, `403`, `429`, `5xx`), com o corpo do erro legível: `error.type`, `error.code` e `request_id`. Os testes SHALL comparar `error.code`, nunca o texto da mensagem.

#### Scenario: Alias desconhecido
- **WHEN** o SDK chama `Messages.Create` com `model: claude-haiku-5-5`
- **THEN** a exceção é de `400` e o corpo traz `error.code: unknown_model`

#### Scenario: Alias fora do Plano
- **WHEN** o SDK de Ana chama `Messages.Create` com `orbita-premium`
- **THEN** a exceção é de `403` e o corpo traz `error.code: alias_not_allowed`

#### Scenario: Orçamento esgotado
- **GIVEN** a Cota de Ana esgotada
- **WHEN** o SDK chama `Messages.Create`
- **THEN** a exceção é de `429`, o corpo traz `error.code: budget_exceeded` e o SDK, configurado sem retry, faz uma só tentativa

#### Scenario: Falha do Provedor
- **GIVEN** o Simulated configurado para falhar com `provider_timeout`
- **WHEN** o SDK chama `Messages.Create` sem retry
- **THEN** a exceção é de `504` e o corpo traz `error.code: provider_timeout`

#### Scenario: Erro de cliente não é repetido
- **GIVEN** o SDK com o retry padrão ligado
- **WHEN** ele recebe um `400` ou `403`
- **THEN** o SDK não repete o pedido e há uma só linha de auditoria para ele

### Requirement: Streaming é recusado de forma legível pelo SDK
Atende à história 3. O pedido com `stream: true`, inclusive o feito por `Messages.CreateStreaming`, SHALL receber `400 streaming_not_supported` como resposta JSON de erro comum (não `text/event-stream`), que o SDK converte em exceção `400` com o código legível, sem falha de parse.

#### Scenario: CreateStreaming recusado
- **WHEN** o SDK chama `Messages.CreateStreaming` com um alias permitido
- **THEN** o SDK lança exceção `400` com `error.code: streaming_not_supported`, e o Simulated registra zero chamadas

#### Scenario: Conteúdo não suportado
- **WHEN** o SDK envia um bloco de imagem
- **THEN** a exceção é de `400` com `error.code: unsupported_content`, e o Simulated registra zero chamadas
