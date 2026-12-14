# Tasks

## 0. Decisões e vocabulário (preparação)

- [x] 0.1 Registrar em `docs/decisoes-mva.md` as decisões novas da proposta (códigos `rate_limited` e `concurrency_limit_exceeded` na lista de erros, formato de `GET /v1/usage` e do `x-orbita-budget-warning`, aviso calculado na Reserva, Reserva registrada com a flag desligada, `GRANT` por coluna) e atualizar o `GLOSSARY.md` (termos **Rate limit** e **Limite de pedidos simultâneos**); verificar que os termos batem com as specs da change.
- [x] 0.2 Adicionar `db/migrations/V004__budget.sql` (tabela `budget_reservations` com `period`, `state`, `UNIQUE (tenant_id, request_id)`, índices, RLS forçado, `GRANT SELECT, INSERT, UPDATE` sem `DELETE`, e `GRANT UPDATE (name) ON teams`); verificar com `docker compose up -d postgres migrate` aplicando limpo e reaplicando sem erro.

## 1. História 2: Reserva atômica e Liquidação (núcleo e banco)

- [x] 1.1 Criar em `Orbita.Gateway.Core` as opções `Orbita:Budget` (`WarnPercent`, `BlockPercent`, `ReservationTtl`, `TtlMargin`), os tipos de `IBudgetLedger` (`ReserveRequest`, `ReserveResult`, `ReservationRef`, `UsageSnapshot`) e a função pura de cálculo do valor da Reserva (entrada estimada × preço + `max_tokens` × preço); verificar com testes unitários do exemplo da spec (0,0035 USD), preço zero e arredondamento.
- [x] 1.2 Implementar `BudgetPolicy` (percentual, aviso a 80%, bloqueio acima de 100%, exatamente 100% aceito, empate, flag desligada, percentuais configuráveis); verificar com testes unitários de cada cenário de aviso e bloqueio da spec.
- [x] 1.3 Implementar `ReserveAsync` em `Orbita.Gateway.Data` com SQL cru na transação do tenant (travar a linha da Equipe, somar liquidado e reservado vigente do mês para Equipe e Usuário, inserir a Reserva); verificar com teste de integração do cenário "Reserva criada antes do Provedor" e de que o `INSERT` de outro Tenant é recusado pelo RLS.
- [x] 1.4 Implementar `SettleAsync` e `ReleaseAsync` idempotentes (só atuam em `state='open'`), com o gasto contado no `period` da Reserva; verificar com testes de integração: diferença devolvida, Liquidação duas vezes, Liquidação depois de liberação e virada de mês (31/12 23:59:58 UTC, Liquidação em 01/01) com `FakeTimeProvider`.
- [x] 1.5 Teste de concorrência da Reserva contra o Postgres do compose: 20 pedidos paralelos com saldo para 5, no Teto da equipe e na Cota; verificar exatamente 5 `200`, 15 `429 budget_exceeded` e soma das Reservas dentro do Teto.
- [x] 1.6 Testes de RLS e privilégios da tabela de Reservas: outro Tenant não vê, `INSERT` em outro Tenant recusado, `DELETE` negado ao papel da aplicação, `monthly_cap_usd` não atualizável pelo papel; verificar que o teste genérico de isolamento de banco passa a incluir a tabela.
- [x] 1.7 Implementar a validade da Reserva (vencida ignorada no saldo e nas contagens) e `BudgetStartupCheck` (validade maior que `(MaxRetries+1) × timeout + teto de espera + margem`, `WarnPercent < BlockPercent`); verificar com testes: queda do Gateway com Reserva em aberto que vence e libera o saldo, Reserva ainda vigente e inicialização falhando citando as opções.

## 2. História 1: bloqueio e aviso no pipeline

- [x] 2.1 Adicionar a `CanonicalError` as fábricas `BudgetExceeded(limite)`, `RateLimited`, `ConcurrencyLimitExceeded` e `ProviderRateLimited` e o campo opcional `RetryAfterSeconds`; a borda Anthropic escreve `retry-after` e o limite barrado em `error`; verificar com testes unitários e de contrato do formato de erro (`error.code` e `x-orbita-error-code`).
- [x] 2.2 Criar `LimitAndReserveStep` entre `InputSizeStep` e o Provedor, consultando `IFeatureFlags` (`BudgetBlocking`) e gravando Reserva e aviso no `RequestContext`; registrar em `ServiceRegistration`; verificar com testes de integração: bloqueio por Teto com dois Usuários da mesma Equipe (Cota sobrando), bloqueio por Cota com Teto sobrando, exatamente 100% aceito e Equipe de outro Tenant sem interferência.
- [x] 2.3 Escrever o header `x-orbita-budget-warning` na borda (`quota=85`, `team_cap=95`, ausente abaixo de 80%, percentual configurável); verificar com testes de integração dos quatro cenários de aviso.
- [x] 2.4 Cobrir a flag `BudgetBlocking`: desligada, o pedido acima de 100% segue com aviso (percentual acima de 100) e a Reserva existe; ligada, `429`; os limites de vazão seguem valendo; verificar com testes de integração via variável de ambiente (padrão do `FeatureFlagsEnvironmentTests`).
- [x] 2.5 Mover o cálculo do custo e a Liquidação para o `SettleStep` depois do Provedor (custo pelo núcleo, tokens de cache cobrados pelo preço de entrada com aviso em log só com metadados); verificar com testes: Simulated com uso em contadores próprios e Provedor devolvendo tokens de cache.
- [x] 2.6 Compensação no `MessagePipeline.RunAsync` (`try/finally` que libera a Reserva em aberto com `CancellationToken.None`); verificar com testes de integração: erro do Provedor, exceção do adaptador e cancelamento do cliente deixam o saldo e os simultâneos como antes.
- [x] 2.7 Incluir no log do pedido o valor reservado, o custo e o motivo do bloqueio (sem conteúdo); verificar com teste que o texto do prompt e da resposta não aparecem no log.

## 3. História 4: limites de vazão por Usuário

- [x] 3.1 Criar as opções `Orbita:Limits` (janela, limite por minuto, simultâneos) com validação de inicialização (menor que 1 impede subir); verificar com testes unitários.
- [x] 3.2 Implementar as contagens do rate limit (com `retry-after` calculado a partir da Reserva mais antiga da janela) e dos simultâneos no mesmo `ReserveAsync`, antes da trava da Equipe e na ordem rate limit, simultâneos, orçamento; verificar com testes de integração: passou do limite, a janela anda (`FakeTimeProvider`), só conta o próprio Usuário, Reserva vencida não conta.
- [x] 3.3 Garantir que o pedido barrado não cria Reserva nem entra na janela e que a ordem das checagens vale (rate limit antes do orçamento, simultâneos antes do orçamento); verificar com testes de integração dos três cenários.
- [x] 3.4 Testes de ausência de estado dos limites: duas instâncias do `GatewayFactory` sobre o mesmo banco compartilham o limite, e a rajada de 20 pedidos paralelos respeita a folga declarada; verificar que o teste de arquitetura continua passando.

## 4. História 3: resiliência frente ao Provedor

- [x] 4.1 Adicionar ao `Orbita.Providers.Simulated` o `Script` (fila de resultados por chamada: sucesso, `CanonicalError` ou exceção) preservando `FailWith`, `Delay` e `Calls`; verificar com teste unitário do Simulated (ordem do script, determinismo mantido).
- [x] 4.2 Implementar `ResilientChatClient` com timeout, no máximo 1 retry só para `provider_error` e `provider_rate_limited`, backoff respeitando `retry-after` até o teto e `TimeProvider.Delay`; registrar a decoração na `IChatClientFactory`; verificar com testes unitários: 5xx e depois sucesso, `retry-after` respeitado, `retry-after` acima do teto, erro não transitório sem retry, timeout sem retry e cancelamento do cliente que não vira timeout.
- [x] 4.3 Mapear o desfecho para os erros canônicos (`502`, `504`, `429 provider_rate_limited` com `retry-after`) e garantir uma só Reserva com retry; verificar com testes de integração: 5xx persistente, `429` persistente, exceção inesperada e contagem de linhas de Reserva.
- [x] 4.4 Opções `Orbita:Resilience` (timeout, `MaxRetries`, backoff base, teto de espera) com validação de inicialização; verificar com testes unitários (`MaxRetries` 2, timeout zero e teto negativo falham citando a opção).
- [x] 4.5 Atualizar o requisito de `gateway-messages` no código e nos testes existentes (`provider_rate_limited` com `retry-after`); verificar que os testes antigos de `provider_timeout` e `provider_error` seguem verdes.

## 5. História 5: `GET /v1/usage`

- [x] 5.1 Implementar `GetUsageAsync` (gasto liquidado, reservado vigente, limite e percentual da Cota e do Teto no mês corrente em UTC); verificar com testes de integração: depois de um pedido, consumo de colega só no Teto, Reserva em andamento, percentual e mês novo.
- [x] 5.2 Criar o endpoint `GET /v1/usage` (token por `Bearer` e `x-api-key`, `403 user_not_provisioned`, tenant só do token) sem Reserva, sem Provedor e fora dos limites de vazão; verificar com testes de integração: `401`, `403`, dez consultas seguidas com rate limit de 3, e header `x-tenant-id` ignorado.
- [x] 5.3 Incluir `GET /v1/usage` no teste genérico de isolamento com Ana e Bruno com consumos diferentes; verificar que cada um recebe só o seu consumo, o seu Plano e o Teto da sua Equipe.

## 6. História 6: adaptador Anthropic

- [x] 6.1 Criar o projeto `Orbita.Providers.Anthropic` (conferir na documentação atual o pacote oficial e a versão, fixar em `Directory.Build.props` se necessário) registrando o `IChatClient` por chave `anthropic` só quando houver a chave (ambiente ou `user-secrets`), sem `tools` na chamada; verificar com testes: sem chave o Gateway sobe no Simulated, alias `anthropic` sem chave falha na inicialização citando alias e provedor, sem valor secreto na mensagem.
- [x] 6.2 Converter erros da Anthropic (timeout, conexão, `429` com `retry-after`, 5xx, demais) para `CanonicalErrorException`; verificar com testes usando `HttpMessageHandler` falso, sem rede e sem chave, incluindo `401` que vira `provider_error` sem a chave na resposta nem no log.
- [x] 6.3 Ampliar o teste de arquitetura (`Core` sem pacote nem projeto da Anthropic, sem EF Core e sem Npgsql) e conferir `.env.example` sem valor e `appsettings*.json` sem chave; verificar rodando o teste de arquitetura e provando que falha com uma referência temporária (revertida em seguida).

## 7. Fechamento

- [x] 7.1 Rodar todos os testes por Docker (`docker compose --profile tests run --rm --build tests`) e conferir que não há `.env` nem `secrets.json` no diff; verificar saída verde.
- [x] 7.2 Atualizar o `AI-LOG.md`: o que foi pedido, o que a IA gerou e o que foi corrigido (inclusive erros da IA), e registrar a pendência de preços reais, a Liquidação que passa a ser transacional com a auditoria na change `gateway-audit-pii` e os limites declarados (folga dos limites de vazão, Liquidação que falha depois da resposta paga).

## 8. Correções da revisão de código (`mattpocock-skills:code-review`)

- [x] 8.1 Renomear `Throttle`/`Throttling` para `RateLimit`/`Limits` (o glossário põe `Throttling` em `_Avoid_`): `LimitAndReserveStep`, `RequestLimitsTests`, capacidade `request-limits`; verificar com `grep -i throttl` sem resultado fora do glossário e do `AI-LOG.md`.
- [x] 8.2 Liquidação e liberação idempotentes e Reserva vencida liquidada, direto no ledger contra o Postgres (`LedgerTests`); verificar os cenários novos de `budget-enforcement`.
- [x] 8.3 `provider_rate_limited` sem `retry-after` do Provedor sai com o teto de espera; verificar com teste unitário do `ResilientChatClient`.
- [x] 8.4 Adaptador Anthropic: ler `retry-after-ms` e data HTTP, mapear timeout para `provider_timeout`, propagar cancelamento embrulhado pelo SDK; verificar com os testes novos de `AnthropicProviderTests`.
- [x] 8.5 Teste de que alias `anthropic` sem adaptador falha citando alias e provedor (`CatalogValidator`); verificar com teste unitário.
- [x] 8.6 Tirar parâmetros opcionais que desligavam a liberação e a resiliência em silêncio (`MessagePipeline` e `ProviderCallStep`), `BudgetExceeded` por enum e validador em arquivo próprio; verificar com a suíte inteira verde.
- [x] 8.7 Isolar as rajadas de 20 pedidos paralelos numa coleção sem paralelismo (`ConcurrencyTests`), por uma falha intermitente em execução completa; segurar o Provedor num portão até as 20 Reservas serem decididas (sem depender de `Delay`) e incluir a distribuição de status na mensagem de falha; verificar com 15 execuções completas seguidas verdes.
