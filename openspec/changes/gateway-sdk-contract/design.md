# Design

## Context

Os testes de integração hoje montam o JSON à mão (`ApiHelpers.PostMessages`, `GetModels`) e leem a resposta como `JsonElement`. O formato Anthropic do Gateway vive em `AnthropicMapper` (entrada e resposta), `AnthropicErrorWriter` (erro) e nas lambdas de `AnthropicEndpoints` (`/v1/models` devolve `type`, `id`, `display_name`, `created_at`, `has_more`, `first_id`...). O token chega por `Authorization: Bearer` e por `x-api-key` (`ServiceRegistration`). O `GatewayFactory` sobe o Gateway real com o Simulated e um emissor de teste e entrega `HttpClient` do `TestServer`. O pacote `Anthropic` `13.20.0` já é dependência de `Orbita.Providers.Anthropic`, que cria `AnthropicClient { ApiKey, HttpClient, BaseUrl, MaxRetries }`. Motivação em `proposal.md`.

Restrições: `Orbita.Gateway.Core` não referencia pacote de provedor (teste de arquitetura); cada teste vai ao projeto certo (`AGENTS.md`); fixtures sem dado pessoal; o teste não pode exigir chave nem rede externa.

## Goals / Non-Goals

**Goals:** provar, com o cliente real, que o formato do Gateway é aceito; fixar o que o SDK vê nos erros e no `stream: true`; deixar uma falha de contrato com mensagem que aponta o campo divergente.

**Non-Goals:** streaming SSE, tool use, imagens, outros SDKs, TLS/HTTP2, qualquer teste contra o provedor real.

## Decisions

### 1. Um `AnthropicClient` por Usuário, sobre o `HttpClient` do `TestServer`

Um helper `SdkClients` (no `Support/` do projeto de integração) cria o cliente: `new AnthropicClient { HttpClient = factory.CreateClient(), BaseUrl = "http://localhost", ApiKey = token, MaxRetries = 0 }`, com variações para `AuthToken` e para o retry padrão. O token vem do `TestIssuer` (Ana, Bruno, e um `client_id` fora da tabela).

**Alternativas:** (a) subir o Gateway numa porta real com Kestrel — mais fiel, porém exige porta livre e atrasa o teste sem provar nada de formato; (b) mockar o `HttpMessageHandler` do SDK — testaria o mock, não o Gateway. O `TestServer` passa pelo pipeline HTTP real do ASP.NET e pelo mesmo serializador do SDK.

### 2. Teste fica em `Orbita.Gateway.IntegrationTests`, uma classe por endpoint

`SdkMessagesTests`, `SdkModelsTests` e `SdkErrorsTests`, mais `SdkClients`, `SdkRequests` e `SdkErrors` em `Support/`. O teste de versão do pacote vai para `Orbita.Architecture.Tests`, porque só lê `.csproj` (regra entre projetos). Usam `GatewayFactory` e o Postgres, então pertencem à integração (regra do `AGENTS.md`). O pacote `Anthropic` entra só neste projeto de testes; o `Core` segue sem ele, e o teste de arquitetura permanece verde.

### 3. O erro é lido da exceção do SDK, pelo código

O SDK lança exceções por status e expõe o corpo bruto do erro. Os testes extraem `error.code` e `request_id` do corpo (`JsonDocument.Parse` sobre o corpo da exceção) por um helper `SdkErrors.CodeOf(ex)`. A comparação é sempre por código (`gateway-messages`: "teste depende do código, não do texto"). Os nomes exatos das exceções e do acesso ao corpo no `13.20.0` são confirmados na tarefa 1.1, lendo o `Anthropic.xml` do pacote, e o helper isola essa dependência num único lugar.

### 4. Retry: padrão desligado nos testes, ligado em um cenário

O SDK repete `429`, `5xx` e erros de conexão por padrão. Os testes usam `MaxRetries = 0` para medir uma tentativa; o cenário "erro de cliente não é repetido" liga o padrão e confere, pelo número de linhas de auditoria do `request_id`, que o `400`/`403` gerou uma só. Isso protege o Gateway de depender de retry do cliente para o orçamento (a idempotência é limite conhecido do MVA).

### 5. Divergência encontrada vira correção no Gateway, com a spec

Se o SDK não desserializar um campo (por exemplo, falta de `display_name`/`created_at` em `/v1/models`, `stop_reason` fora do enum, `id` do `Message` vazio), o teste falha. A correção é no `AnthropicMapper` ou no endpoint, e a spec afetada (`gateway-messages` ou `model-catalog`) recebe o delta via `/openspec-update-change` **antes** do código ("Spec e código não podem divergir").

### 6. Isolamento sem fixture nova

Para o cenário de isolamento de `/v1/models`, os dois Tenants do seed (`vertice` e `acme`) já têm Planos distintos (básico e premium). O teste confere que a lista de cada um vem do **Plano no banco**, não do token nem de uma lista global, mudando o Plano de um Usuário de teste dentro da transação do teste e restaurando-o ao fim (padrão já usado nos testes de Plano), em vez de criar alias exclusivo.

## Divergências de formato encontradas (tarefa 1.1)

Nenhuma. O SDK `13.20.0` desserializou `Message`, `Models.List` e os erros sem ajuste; nenhum arquivo de `src/` mudou.

## Risks / Trade-offs

- **O SDK `13.20.0` muda de comportamento numa atualização** → versão fixa e igual à do adaptador; subir é uma decisão consciente com o teste de contrato como rede.
- **A exceção do SDK não expõe o corpo como esperado** → o helper `SdkErrors` concentra o acesso; a tarefa 1.1 confirma antes dos testes. Se o corpo não for acessível, o teste lê pelo handler de resposta bruta do SDK.
- **`TestServer` não prova HTTP real** → aceito: formato é o contrato; TLS/HTTP2 não são do MVA. O `docker compose up` com a CLI Dev (`proto-dev-cli`) é a prova de ponta a ponta.
- **O teste achar divergência grande no meio do prazo** → a tarefa 1.1 lista as divergências primeiro; correção pequena entra aqui, correção grande volta para a Sabrina decidir.

## Migration Plan

Sem migração. Rollback: remover a referência ao pacote e os arquivos de teste.

## Open Questions

- Nenhuma.

## Fatos do SDK `13.20.0` (tarefa 0.3)

- Exceções em `Anthropic.Exceptions`: `AnthropicBadRequestException` (400), `AnthropicUnauthorizedException` (401), `AnthropicForbiddenException` (403), `AnthropicRateLimitException` (429), `Anthropic5xxException`, `Anthropic4xxException`, `AnthropicUnexpectedStatusCodeException`. Base de serviço `AnthropicServiceException` expõe `Body`, `ErrorCode`, `Type`, `ApiMessage`; `AnthropicApiException` expõe `RequestID`.
- Cliente: `AnthropicClient { HttpClient, BaseUrl, ApiKey, AuthToken, MaxRetries, Timeout, ExtraHeaders }`. O helper `SdkErrors` lê `Body` com `JsonDocument` e não depende de `ErrorCode` do SDK, que pode seguir outro formato.
