# Tasks

## 0. Decisões e vocabulário (preparação)

- [x] 0.1 Registrar em `docs/decisoes-mva.md` as decisões novas da proposta (`503 audit_unavailable` só para o Pedido bloqueado, as três classes de falha da auditoria — bloqueado falha fechado; `200` e erro do Provedor tentam de novo e devolvem o desfecho original —, mapeamento de status, `error_code`, tipos de ocorrência, `timestamp` de recebimento, sem FK em `team_id` e `user_id`, liberação com auditoria) e retirar o trecho "até a change `gateway-audit-pii`, a Liquidação roda em transação própria"; verificar que os termos batem com as specs da change e com `GLOSSARY.md` (acrescentar **Ocorrência mascarada** se a revisão aprovar).
- [x] 0.2 Adicionar `db/migrations/V005__audit.sql`: tabela `audit_log` (colunas, `CHECK` de status, PK `(tenant_id, request_id, timestamp)`, índice `(tenant_id, timestamp)`), RLS habilitado e forçado com políticas só de `SELECT` e `INSERT`, `REVOKE ALL` e `GRANT SELECT, INSERT` ao `orbita_app`, função e gatilhos `BEFORE UPDATE OR DELETE` e `BEFORE TRUNCATE`; verificar com `docker compose up -d postgres migrate` aplicando limpo e reaplicando sem erro.

## 1. História 1: CPF e e-mail mascarados antes do Provedor, restaurados na resposta

- [x] 1.1 Criar em `Orbita.Gateway.Core` o validador de dígitos do CPF e o detector de CPF (formatado sempre; só dígitos com verificadores válidos, 11 dígitos exatos, não todos iguais) e de e-mail; verificar com testes unitários dos três casos do doc (formatado inválido mascara, só dígitos válido mascara, só dígitos inválido não), de onze dígitos iguais, de 12 dígitos e de dígito colado. Os CPFs dos testes são sintéticos, gerados por função de teste com dígitos verificadores válidos.
- [x] 1.2 Implementar `MaskSession` e `PiiMasker` (tokens `[CPF_n]` e `[EMAIL_n]` estáveis dentro do Pedido, contagem por aparição, tempo limitado por entrada); verificar com testes unitários: mesmo valor repete o token, valores distintos numeram, texto sem dado igual ao original, contagem por tipo contagem por aparição (mesmo e-mail três vezes conta 3), histórico com mensagem `assistant` mascarada com os mesmos tokens em dois Pedidos iguais, e texto patológico (100 mil repetições) dentro do limite de tempo.
- [x] 1.3 Criar `MaskingStep` entre `ValidateRequestStep` e a Rota (texto das mensagens e `system`), guardando `MaskMap` e `MaskCounts` no `RequestContext`; registrar em `ServiceRegistration`; verificar com teste de integração: o Simulated recebe só `[CPF_1]` e `[EMAIL_1]`, o `system` também é mascarado e a estimativa de tokens conta o texto mascarado.
- [x] 1.4 Criar `RestoreStep` depois do Provedor (uma passada sobre `\[[A-Z_]+_\d+\]` com consulta ao mapa; token desconhecido fica como veio); verificar com testes unitários (`[CPF_1]` e `[CPF_10]` sem corromper um ao outro, token inventado) e de integração (Simulated repetindo o prompt devolve CPF e e-mail originais, e dois Pedidos seguidos não compartilham mapa).
- [x] 1.5 Teste de que o mapa e os valores não vazam: o log do Pedido traz só `masked_*` com contagens, e nenhum trecho do texto, do CPF nem do e-mail aparece no log; verificar capturando o log de um Pedido com dois CPFs e um e-mail.

## 2. História 2: segredos de código atrás da flag SecretMasking

- [x] 2.1 Acrescentar ao `PiiMasker` os detectores `aws_key`, `api_key`, `private_key` (com e sem `END`) e `password` (mantém o nome do campo), aplicados antes de CPF e e-mail e só quando a flag permite; verificar com testes unitários dos quatro tipos, dos falsos positivos (`sk-curto`, `AKIA` curto, "password" sem `=`) e do bloco sem fim.
- [x] 2.2 Ligar `MaskingStep` a `IFeatureFlags` (`SecretMasking`), sem cache; verificar com testes de integração: ligada mascara os quatro tipos no `diff` enviado ao Provedor; desligada (`FeatureManagement__SecretMasking=false`, padrão de `FeatureFlagsEnvironmentTests`) o segredo passa, mas o CPF continua mascarado.

## 3. História 3: uma linha de auditoria por Pedido, sem conteúdo

- [x] 3.1 Criar `AuditRecord`, `AuditOutcome` (mapeamento de status: `200` `ok`; `400`, `403`, `429` de limites e de orçamento `bloqueado`; `5xx`, `provider_rate_limited` e cancelamento `erro`) e `AuditRecordFactory.From(context, outcome)` no `Core`, mais a entidade e o mapeamento de `audit_log` no `Data`; verificar com testes unitários do mapeamento (um por código de erro canônico) e de que nenhum campo aceita texto livre.
- [x] 3.2 Mudar `IBudgetLedger` para `SettleAsync(reserva, custo, audit)`, `ReleaseAsync(reserva, audit)` e `RecordAuditAsync(tenantId, audit)`, cada um em uma transação do tenant com o `UPDATE` da Reserva (só `state = 'open'`) e o `INSERT` da auditoria em SQL cru parametrizado; verificar com testes de integração: linha e Liquidação juntas, custo da linha igual ao `settled_usd`, liberação com linha `erro`, Liquidação duas vezes sem contar o gasto duas vezes, e `RecordAuditAsync` sem Reserva.
- [x] 3.3 Mover o fechamento do Pedido para o `RequestCloser` (`CloseAsync`, chamado por `MessagePipeline.RunAsync`: sucesso liquida, erro libera, sem Reserva grava só a linha), removendo `SettleStep` e a liberação do `finally`, e acrescentar `CloseFailedAsync` para o `400` de corpo malformado no endpoint; verificar com testes de integração de uma linha por tipo de desfecho: atendido, `unknown_model`, `alias_not_allowed`, `context_too_large`, `budget_exceeded`, `rate_limited`, `provider_error`, `provider_timeout`, `provider_rate_limited`, corpo malformado, `user_not_provisioned` (com `team_id` e `user_id` nulos) e cancelamento (`client_cancelled`).
- [x] 3.4 Verificar que o `401` não gera linha e que `GET /v1/models` e `GET /v1/usage` também não; verificar com testes de integração que contam as linhas antes e depois.
- [x] 3.5 Preencher os campos da linha a partir do contexto (Frente do `azp`, Alias, Provedor, modelo, motivo da Rota, tokens, custo, `masked_counts` em `jsonb`, `timestamp` do recebimento com `TimeProvider`); verificar com teste de integração do pedido `orbita-auto` com `tools` (alias e motivo iguais aos headers), da Frente `Office` contra `sem_frente` e das contagens `{"cpf":2,"email":1}`.
- [x] 3.6 Teste de ausência de conteúdo: um pedido atendido e um recusado com texto reconhecível; verificar que nenhuma coluna das duas linhas, lida como texto, contém o trecho nem o CPF nem o e-mail.
- [x] 3.7 Atualizar o log do Pedido com `masked_*` e `audit_status`; verificar com o teste da tarefa 1.5.

## 4. História 4: imutabilidade e isolamento garantidos pelo banco

- [x] 4.1 Teste de banco com o papel da aplicação (`UPDATE`, `DELETE` e `TRUNCATE` falham com erro de permissão; `GRANT` falha por não ser dono) e com o papel dono (`TestDb.OwnerConnectionString`; os gatilhos bloqueiam `UPDATE`, `DELETE` e `TRUNCATE`); verificar no estilo de `BudgetSchemaTests`.
- [x] 4.2 Teste de catálogo: `audit_log` com RLS habilitado e forçado, só políticas de `SELECT` e `INSERT`, índice `(tenant_id, timestamp)` e `tenant_id` na chave primária; verificar também que o teste genérico de tabelas (`TenancySchemaTests`) passa a incluir `audit_log`.
- [x] 4.3 Teste de RLS da tabela: conexão de `vertice` não lê nem insere linha de `acme`, conexão sem `app.tenant_id` lê zero linhas, e conexão reaproveitada não enxerga o tenant anterior; verificar no estilo de `RlsTests`.
- [x] 4.4 Teste de migration: reaplicar `V005` sobre banco já migrado não falha e mudar o arquivo aplicado falha por checksum (comportamento do Flyway); verificar com `docker compose up migrate` duas vezes.

## 5. História 5: falha ao gravar a auditoria

- [x] 5.1 Criar o erro canônico `audit_unavailable` (`503`), a tradução na borda Anthropic (`error.type`, `error.code`, `request_id`, `x-orbita-error-code`, sem mensagem do banco) e a opção `Orbita:Audit` (`RetryDelay`, não negativo, validada na inicialização); verificar com testes unitários do erro e da validação.
- [x] 5.2 Criar o gancho de teste de falha (`DbCommandInterceptor` registrado só no `GatewayFactory`, que lança no `INSERT INTO audit_log` na primeira chamada ou em todas); verificar com teste de que, sem o gancho, a gravação funciona e o gancho não existe no host de produção.
- [x] 5.3 Implementar `AuditOutcome.FailurePolicy` (três classes: bloqueado, atendido e erro do Provedor ou cancelamento) e a regra do Pedido bloqueado no `CloseAsync` (falha de gravação vira `503 audit_unavailable`, sem segunda tentativa e sem linha, Reserva vence); verificar com teste unitário da classificação de cada código canônico e testes de integração: `alias_not_allowed` e `rate_limited` com a auditoria fora, zero chamadas ao Simulated, uma só tentativa de gravação e o saldo liberado ao vencer (`FakeTimeProvider`).
- [x] 5.4 Implementar a regra do Pedido atendido (uma segunda tentativa; persistindo, `200`, Reserva vence, log crítico `audit_contingency` só com metadados); verificar com testes de integração: falha só na primeira (`200`, linha, sem contingência) e falha persistente (`200`, sem linha, saldo liberado depois da validade, gasto do mês sem o custo do pedido, log com o marcador, tokens, custo e `error_code`, e sem texto do prompt nem da resposta).
- [x] 5.5 Implementar a regra do Pedido com erro do Provedor ou cancelado (uma segunda tentativa; persistindo, devolve o erro original, Reserva vence, contingência com o `error_code` original); verificar com testes de integração: `provider_error` com a gravação falhando só na primeira (`502`, linha `erro`, sem contingência) e persistente (`502`, sem linha), `provider_timeout` persistente (`504`, não `503`) e cancelamento do cliente.
- [x] 5.6 Teste de atomicidade: falha injetada no insert da auditoria de um pedido atendido deixa a Reserva em aberto (nenhum gasto liquidado) e nenhuma linha; verificar contra Postgres real.

## 6. Testes transversais

- [x] 6.1 Teste de concorrência da auditoria: 20 pedidos paralelos de Usuários diferentes resultam em exatamente 20 linhas, uma por `request_id`, e o teste de concorrência da Reserva (20 por 5) continua passando; verificar no `ConcurrencyTests`.
- [x] 6.2 Teste de ausência de estado da auditoria e do mapa: duas instâncias do `GatewayFactory` sobre o mesmo banco gravam cada uma as suas linhas, e o mapa de um Pedido nunca aparece no outro; verificar com Pedidos intercalados com CPFs diferentes.
- [x] 6.3 Confirmar que o teste de arquitetura segue verde (`Core` sem EF Core, Npgsql nem pacote de provedor) e que os novos testes estão nos projetos certos de `tests/` (detector, mapeamento e restauração em `UnitTests`; tudo que usa `GatewayFactory` ou `TestDb` em `IntegrationTests`).

## 7. Fechamento

- [x] 7.1 Rodar todos os testes por Docker (`docker compose --profile tests run --rm --build tests`) e conferir que não há `.env` nem `secrets.json` no diff; verificar saída verde.
- [x] 7.2 Atualizar o `AI-LOG.md`: o que foi pedido, o que a IA gerou e o que foi corrigido (inclusive erros da IA), e registrar os limites declarados para o documento de arquitetura (Mascaramento por formato, restauração só sem streaming, superusuário e DBA ainda alteram a trilha, contingência sem alerta real até a observabilidade).
