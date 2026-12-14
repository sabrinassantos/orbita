# Design

## Context

O pipeline hoje é: usuário → streaming → validação → Rota → tamanho de entrada → Provedor (`MessagePipeline` com `IPipelineStep` sobre um `RequestContext`). O custo é calculado em `ProviderCallStep` e descartado; `UserInfo` já traz a Cota (`PlanInfo.MonthlyQuotaUsd`) e o Teto (`TeamInfo.MonthlyCapUsd`). O acesso ao banco passa por `TenantScopedDbContextFactory` (conexão, transação e `set_config('app.tenant_id', ..., true)`), e o papel `orbita_app` só tem `SELECT` nas quatro tabelas de estrutura. O `IFeatureFlags` com `BudgetBlocking` existe (change `gateway-feature-flags`). Decisões em `docs/decisoes-mva.md` ("Plano, cota e orçamento" e "Limites de vazão"); motivação em `proposal.md`.

Restrições: Gateway sem estado (nenhum contador ou cache em memória); `Core` sem EF Core, Npgsql nem pacote de provedor; todo acesso a dado de Tenant sob RLS na transação do pedido; custo sempre pelo núcleo; conteúdo nunca em log.

## Goals / Non-Goals

**Goals:** Teto da equipe e Cota exatos sob concorrência; Reserva que nunca fica presa (liberação, validade); limites de vazão sem estado; resiliência frente ao Provedor com erros canônicos; medidor `GET /v1/usage`; adaptador Anthropic atrás de `IChatClient`.

**Non-Goals:** streaming, auditoria (change 4), métricas OTel, API de administração, preços reais (dependem da Sabrina), cache de contadores (Fase 3, gatilho: p95 da Reserva acima de 50 ms).

## Decisions

### 1. Uma tabela de Reservas é o único livro de gasto
Não há coluna "gasto acumulado". A tabela `budget_reservations` (`tenant_id`, `id`, `request_id`, `team_id`, `user_sub`, `period` (primeiro dia do mês UTC, `date`), `reserved_usd`, `settled_usd` nulo, `state` (`open`, `settled`, `released`), `created_at`, `expires_at`, `settled_at`) guarda tudo. Contas:

- **gasto liquidado** do mês = `SUM(settled_usd) WHERE state='settled' AND period = :mês`;
- **reservado vigente** = `SUM(reserved_usd) WHERE state='open' AND expires_at > :agora AND period = :mês`;
- **comprometido** = gasto + reservado. Cota filtra por `user_sub`; Teto filtra por `team_id`.

`period` é gravado na criação, então a Liquidação depois da virada do mês não migra o gasto (decisão do doc). Índices: `(tenant_id, team_id, period, state)` e `(tenant_id, user_sub, created_at)` (rate limit e simultâneos). PK `(tenant_id, id)`; `UNIQUE (tenant_id, request_id)` impede duas Reservas para o mesmo pedido (o retry reaproveita a Reserva). O `team_id` é o da Equipe do Usuário no momento do pedido; mudar de Equipe no meio do mês não reescreve o histórico. *Alternativa:* contador por Equipe atualizado em cada pedido (`UPDATE ... SET spent = spent + x`). Recusada pelo doc: com Reservas vencidas ignoradas, exigiria rotina de limpeza ou soma na leitura de qualquer forma, e o contador vira estado que diverge do histórico.

### 2. A trava é a linha da Equipe, não a tabela de Reservas
A Reserva roda numa transação do `TenantScopedDbContextFactory`:

```sql
-- 1) contagens de vazão (sem trava), 2) trava e saldo, 3) insert
SELECT id FROM teams WHERE tenant_id = @t AND id = @team FOR UPDATE;
SELECT COALESCE(SUM(...)) ... ;   -- gasto + reservado: Equipe e Usuário (um SELECT com FILTER)
INSERT INTO budget_reservations (...) VALUES (...);
```

Como todo Usuário pertence a exatamente uma Equipe, travar a Equipe serializa tanto o Teto quanto a Cota (que é por Usuário, dentro da Equipe). Um pedido concorrente espera o `COMMIT` do anterior e depois lê o saldo já com a Reserva dele (no `READ COMMITTED` o `SELECT` seguinte vê as linhas commitadas). Dois pedidos de Equipes diferentes não se bloqueiam. Tudo em SQL cru via `ExecuteSqlInterpolatedAsync` e `SqlQueryRaw` (parâmetros, nunca concatenação); o EF só fornece a conexão e a transação. O padrão "carregar, alterar e `SaveChanges`" não é usado.

**Privilégio:** o Postgres exige `UPDATE` em ao menos uma coluna para `SELECT ... FOR UPDATE`. A migration faz `GRANT UPDATE (name) ON teams TO orbita_app`, sem tocar em `monthly_cap_usd` (o Teto continua só alterável pelo dono; a API de `gateway-admin` decide depois como alterá-lo). O RLS de `teams` continua valendo. *Alternativas:* (a) tabela própria `team_budget_locks` só para a trava (mais uma tabela com RLS e seed); (b) `pg_advisory_xact_lock(hashtext(team_id))` (sem privilégio extra, mas colisão de hash e o doc pede a linha). Escolhido o `GRANT` por coluna: é o mínimo e prova-se por teste (o papel não consegue atualizar `monthly_cap_usd`).

### 3. Costura `IBudgetLedger` no Core, implementação no Data
```csharp
interface IBudgetLedger {
  Task<ReserveResult> ReserveAsync(ReserveRequest r, CancellationToken ct); // aceita, ou barrado com o motivo
  Task SettleAsync(ReservationRef r, decimal costUsd, CancellationToken ct); // idempotente
  Task ReleaseAsync(ReservationRef r, CancellationToken ct);                 // idempotente
  Task<UsageSnapshot> GetUsageAsync(string tenantId, UserInfo user, DateTimeOffset now, CancellationToken ct);
}
```
`ReserveRequest` leva o valor, as quatro cifras de limite (Cota, Teto, percentuais), os limites de vazão e a flag de bloqueio já resolvida (o `Core` consulta `IFeatureFlags` e passa o booleano; o ledger não conhece flag). `ReserveResult` é uma união: `Accepted(reservation, comprometido por limite)` ou `Denied(RateLimited(retryAfter) | ConcurrencyExceeded | BudgetExceeded(limite))`. Rate limit, simultâneos e orçamento ficam no mesmo método porque compartilham a transação e a ordem é parte do comportamento. As decisões de percentual (aviso ou bloqueio) são **funções puras** no `Core` (`BudgetPolicy.Evaluate(comprometido, limite, opções)`), testadas sem banco; o ledger só calcula e devolve as somas.

**Idempotência:** `Settle` e `Release` só atuam sobre `state='open'` (`UPDATE ... WHERE state='open'`), então duas chamadas contam uma vez e uma Liquidação depois de uma liberação não faz nada. `Settle` de uma Reserva vencida mas ainda `open` é aceito (o gasto real aconteceu); fica registrado em log como aviso.

**Liquidação de Reserva vencida:** `Settle` aceita Reserva `open` mesmo vencida: o custo real aconteceu e precisa constar no gasto. O saldo dela pode já ter sido liberado a outros pedidos, então o Teto pode ser ultrapassado por esse valor; é limite declarado (a validação de inicialização da validade torna o caso raro).

**Liquidação e auditoria:** o doc exige a linha de auditoria na mesma transação da Liquidação. Como a auditoria é da change 4, `SettleAsync` hoje abre a própria transação. A change 4 troca a assinatura para executar a Liquidação e o insert da auditoria juntos (delta de spec dela, e uma tarefa registrada aqui para não esquecer). Não se antecipa a tabela de auditoria por causa disso.

### 4. Pipeline: Reserva, chamada e compensação
Ordem nova: usuário → streaming → validação → Rota → tamanho de entrada → **`LimitAndReserveStep`** → Provedor (com resiliência) → **`SettleStep`**. Um só passo faz as três checagens e a Reserva (uma chamada ao ledger, uma transação), preservando a ordem do doc (rate limit, simultâneos, orçamento). O passo guarda a Reserva no `RequestContext`.

A compensação fica no `MessagePipeline.RunAsync`: um `try/finally` que, se o `RequestContext` tem Reserva ainda aberta (sem Liquidação), chama `ReleaseAsync` com `CancellationToken.None` (cancelar o pedido não pode cancelar a liberação). Assim cobre erro canônico, exceção inesperada e cancelamento do cliente num único lugar, em vez de cada passo lembrar de liberar. A queda do processo é coberta pela validade da Reserva.

`Settle` falhando (banco indisponível depois de o Provedor responder): o cliente recebe a resposta (já foi paga), o erro vai para o log, e a Reserva vence sozinha e libera o saldo; o custo desse pedido não entra no gasto. É o mesmo princípio do doc para a auditoria ("perder uma resposta paga seria pior") e fica declarado como limite. Uma nova tentativa de `Settle` (uma vez) antes de desistir.

### 5. Aviso e bloqueio
`BudgetPolicy` recebe, para Cota e Teto, `comprometido` (gasto + reservado vigente **mais a nova Reserva**) e `limite`. Percentual = `floor(comprometido / limite × 100)`. Regras: se `comprometido > limite` em qualquer um dos dois e `BudgetBlocking` verdadeira → `BudgetExceeded(limite que estourou)`; se estourou com a flag falsa, ou se o maior percentual for ≥ `WarnPercent` → aviso com o limite de maior percentual (`quota` ou `team_cap`; empate: `team_cap`). `BlockPercent` (padrão 100) e `WarnPercent` (padrão 80) ficam em `Orbita:Budget`; `WarnPercent` precisa ser menor que `BlockPercent`, validado na inicialização. Se os dois limites estouram, a resposta cita o `team_cap` (o que mais atinge os colegas); a ordem é determinística. O header é `x-orbita-budget-warning: quota=85`. O `429 budget_exceeded` traz o limite barrado no corpo (`error.message` e o campo `limit` em `error`), mas o contrato de teste é só o `error.code`.

Com a flag desligada, a Reserva é inserida mesmo acima do limite (decisão da proposta): o gasto real aparece no `GET /v1/usage` com percentual acima de 100, em vez de sumir.

### 6. Resiliência como decorador de `IChatClient`
`ResilientChatClient` (no `Core`, só BCL e `Microsoft.Extensions.AI`) envolve o `IChatClient` devolvido pela `IChatClientFactory`: aplica o timeout (`CancellationTokenSource.CreateLinkedTokenSource` com `CancelAfter`, distinguindo timeout de cancelamento do cliente), no máximo `MaxRetries` (0 ou 1) e o backoff. Decide o retry pelo tipo do erro canônico: o adaptador lança `CanonicalErrorException` com códigos `provider_error` (transitório) e `provider_rate_limited` (com `RetryAfter`); `provider_timeout` e erros definitivos não repetem. O backoff é `min(retry-after do Provedor ?? BackoffBase, RetryAfterCap)`. A espera usa `TimeProvider.Delay`, para o teste não dormir de verdade.

`CanonicalError` ganha `RetryAfterSeconds` (nulo por padrão) e fábricas `BudgetExceeded`, `RateLimited`, `ConcurrencyLimitExceeded` e `ProviderRateLimited`. A borda Anthropic escreve `retry-after` quando o valor existe (uma só função, a que já escreve o `x-orbita-error-code`). `Simulated` ganha uma **fila de resultados por chamada** (`Script`: sucesso, `CanonicalError`, ou exceção) além do `FailWith` existente, para o teste de "5xx na primeira, sucesso na segunda".

Validação de inicialização (`BudgetStartupCheck`, no mesmo padrão do `FeatureFlagsStartupCheck`): `ReservationTtl > (MaxRetries + 1) × ProviderTimeout + RetryAfterCap + TtlMargin`; `MaxRetries ∈ {0,1}`; `WarnPercent < BlockPercent`; limites de vazão ≥ 1; janela do rate limit > 0. Todas as mensagens citam os nomes das opções.

### 7. Limites de vazão no mesmo SQL
Rate limit: `SELECT COUNT(*), MIN(created_at) FROM budget_reservations WHERE tenant_id=@t AND user_sub=@u AND created_at > @agora - janela` (todas as Reservas, em qualquer estado, e também as dos pedidos que o Provedor falhou: o rate limit mede tentativas aceitas). O `retry-after` é `ceil(MIN(created_at) + janela - agora)`, no mínimo 1. Simultâneos: `COUNT(*) WHERE state='open' AND expires_at > @agora`. As duas contagens vêm **antes** da trava da Equipe (pedido barrado não segura a trava nem consome saldo), por isso não são atômicas com a inserção: sob rajada, a contagem passa do limite por uma folga de até o número de pedidos paralelos, declarada no doc e aceita pelo teste (o saldo continua exato).

### 8. Relógio e mês
`TimeProvider` injetado no `Core` e no ledger (`GetUtcNow()` vira parâmetro das consultas; o SQL não usa `now()`). Os testes avançam um `FakeTimeProvider` sem dormir (virada de mês, janela de 60 s, validade da Reserva). O mês é `new DateOnly(utc.Year, utc.Month, 1)`.

### 9. `GET /v1/usage`
Handler fino na `Api` que resolve o Usuário (`IUserDirectory`) e chama `GetUsageAsync`. Resposta:

```json
{ "period": { "start": "2026-12-01T00:00:00Z", "end": "2027-01-01T00:00:00Z" },
  "quota":    { "spent_usd": 0.0010, "reserved_usd": 0, "limit_usd": 5.0, "percent": 0 },
  "team_cap": { "spent_usd": 0.0030, "reserved_usd": 0, "limit_usd": 50.0, "percent": 0 } }
```
`percent = floor((spent + reserved) / limit × 100)`. Valores como número decimal (nunca `float` na conta; `decimal` no `Core` e `numeric` no banco). Mesma autenticação e mesmo `403 user_not_provisioned` do `/v1/models`. O teste genérico de isolamento ganha a rota.

### 10. Adaptador Anthropic
Projeto `Orbita.Providers.Anthropic` com o pacote oficial do SDK (confirmar nome e versão ao aplicar, na documentação atual; o ADR-001 diz que `AnthropicClient` expõe `IChatClient`). Registra `anthropic` por `AddChatClientProvider` só se `Anthropic:ApiKey` (ambiente `ANTHROPIC_API_KEY` ou `user-secrets`) existir; sem chave não registra, e o `CatalogValidator` já falha se um alias aponta para um provedor sem adaptador (a mensagem existente cita o alias e o provedor). Um `DelegatingHandler`/captura converte `HttpRequestException`, timeout, `429` (lendo `retry-after`) e 5xx para `CanonicalErrorException`; qualquer outro erro vira `provider_error`. Nada de `tools` na chamada (limite da change 2). O Catálogo do repositório continua apontando para `simulated`; trocar para `anthropic` é editar o `appsettings`/variável, com os preços reais (ver Open Questions). Teste do adaptador com `HttpMessageHandler` falso, sem rede e sem chave.

### 11. Testes
- **Unitários** (`Orbita.Gateway.UnitTests`, sem banco): `BudgetPolicy` (80%, 100% exato, flag, empate), cálculo da Reserva, `ResilientChatClient` (com `FakeTimeProvider` e `Simulated` com `Script`), validações de inicialização, conversão de erros do adaptador Anthropic com handler falso.
- **Integração** (`Orbita.Gateway.IntegrationTests`, Postgres do compose): concorrência 20 por 5 (Teto e Cota), dois Usuários esgotando o Teto, virada de mês, queda do Gateway (Reserva em aberto vencida), liberação em erro e em cancelamento, limites de vazão (inclusive duas instâncias via `GatewayFactory` duas vezes), `GET /v1/usage`, RLS e privilégios da tabela de Reservas (`DELETE` negado, `monthly_cap_usd` não atualizável pelo papel), teste genérico de isolamento.
- **Arquitetura:** `Core` continua sem EF Core, Npgsql e pacote da Anthropic; `Data` e o adaptador novos entram na checagem de dependências.

## Risks / Trade-offs

- **Estimativa grosseira superestima a Reserva** (÷ 3 mais `max_tokens` inteiro) e pode barrar um pedido que, liquidado, caberia, sobretudo perto do limite → aceito: a Liquidação devolve a diferença e o estimador está em configuração; a apresentação declara o conservadorismo.
- **Teto serializa por Equipe:** uma Equipe muito ativa faz fila na linha dela → o trecho crítico é só leitura de soma mais um insert (p95 esperado de poucos ms); gatilho do doc para cache de contadores é p95 da Reserva acima de 50 ms (Fase 3).
- **`SUM` sobre Reservas do mês cresce com o uso** → o índice cobre `(tenant, team, period, state)`; a coluna `period` limita a leitura ao mês; sem rotina de limpeza no MVA (a tabela cresce por pedido; particionar fica com a auditoria na Fase 3).
- **Folga dos limites de vazão** sob rajada (contagem e insert não atômicos) → declarada; o saldo, que é o que custa dinheiro, continua exato.
- **Liquidação que falha depois da resposta paga** deixa o pedido sem custo contado até a Reserva vencer → uma nova tentativa e log de contingência; declarado como limite (a auditoria da change 4 herda o mesmo princípio).
- **`GRANT UPDATE (name)` em `teams`** é um privilégio que existe só para a trava → coluna sem efeito de negócio, coberta por teste de que o Teto não é atualizável pelo papel da aplicação.
- **Preço zero no Catálogo** faz o orçamento nunca bloquear → aviso de inicialização que já existe (preço "a preencher") e pendência de preços reais antes da demonstração.
- **Retry de pedido do cliente cobra duas vezes** (sem idempotência) → limite conhecido, Fase 1.

## Migration Plan

1. `db/migrations/V004__budget.sql` (Flyway, serviço `migrate`): tabela, RLS `ENABLE` e `FORCE` com política por `tenant_id`, `GRANT SELECT, INSERT, UPDATE ON budget_reservations TO orbita_app` (sem `DELETE`) e `GRANT UPDATE (name) ON teams TO orbita_app`. Migration nova (nunca editar V001 a V003: checksum).
2. Atualizar `docs/decisoes-mva.md` (decisões da proposta) e `GLOSSARY.md` antes do código (regra do repositório).
3. Core, Data, Api, Simulated e adaptador Anthropic, em fatias por história (ver `tasks.md`).
4. Rollback: remover os passos do pipeline e reverter para a V003 num banco novo (a V004 só adiciona); não há dado a migrar. Em banco já com V004 aplicada, criar a V005 de reversão, nunca editar a V004.

## Open Questions

- **Preços reais do Catálogo:** a Sabrina precisa confirmar os valores na página oficial de preços da Anthropic antes da demonstração. Esta change entrega a lógica e testes com catálogo de teste de preços fictícios; os valores reais entram no `appsettings` fora do código da change (e o `PricePending` continua marcando "a preencher").
- **Valores padrão dos limites de vazão e do timeout** (sugestão: 30 pedidos por minuto, 5 simultâneos, timeout de 60 s, teto de espera de 5 s, validade da Reserva de 5 minutos): podem ser ajustados no `appsettings` sem mudar spec nem tarefas.
