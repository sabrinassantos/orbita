# Design

## Context

Hoje o pipeline é: usuário → streaming → validação → Rota → tamanho de entrada → `LimitAndReserveStep` → Provedor (resiliente) → `SettleStep`, com `MessagePipeline.RunAsync` liberando a Reserva num `finally`. O `AnthropicEndpoints.Messages` lê o JSON, monta o `RequestContext` e escreve o log de metadados. `IBudgetLedger` (Core) tem `ReserveAsync`, `SettleAsync`, `ReleaseAsync` e `GetUsageAsync`, implementada em `Orbita.Gateway.Data.BudgetLedger` sobre `TenantScopedDbContextFactory` (conexão, transação e `set_config('app.tenant_id', ..., true)`). Quando o Pedido falha, hoje não sobra rastro além do log. O `RequestContext` já guarda usuário, modelo, Rota, estimativa, resposta, uso, custo e Reserva. As decisões vêm de `docs/decisoes-mva.md` ("Mascaramento", "Trilha de auditoria") e do ADR-004; a motivação, de `proposal.md`.

Restrições: Gateway sem estado; `Core` sem EF Core, Npgsql nem pacote de provedor; todo acesso a dado de Tenant sob RLS na transação; conteúdo nunca em log nem auditoria; custo só pelo núcleo; fixtures sem dado real.

## Goals / Non-Goals

**Goals:** nenhum CPF, e-mail ou segredo chega ao Provedor; a resposta volta com os dados originais; uma linha de auditoria por Pedido autenticado, atômica com a Liquidação, imutável para a aplicação; falha de gravação previsível.

**Non-Goals:** streaming, consulta da auditoria (`gateway-admin`), métricas e alertas reais (`gateway-observability`), cópia externa e prova de adulteração (Fase 1), nomes e outros dados pessoais.

## Decisions

### 1. Mascaramento é um passo do núcleo, com um detector puro

`MaskingStep` roda **depois de `ValidateRequestStep` e antes da Rota**, então o estimador, a Rota, o `MaxInputTokens` e a Reserva já leem o texto mascarado (o doc: "caracteres do texto já mascarado"). Ele troca os blocos de texto de `context.Request.Messages` (incluindo `system`, que o mapeador já põe como mensagem) e guarda o resultado no `RequestContext`: `MaskMap` (token → valor) e `MaskCounts` (tipo → quantidade). A troca vale para todas as mensagens, também as do papel `assistant` do histórico, porque o Provedor as lê (ver "Decisões tomadas na revisão").

O detector é uma classe pura `PiiMasker` no `Core` (`Mask(string text, MaskSession session, bool secrets)`), sem I/O:

| Tipo | Detecção | Token |
|---|---|---|
| `cpf` | formatado `\d{3}\.\d{3}\.\d{3}-\d{2}`: sempre. Só dígitos: 11 dígitos sem dígito vizinho, verificadores válidos, não todos iguais | `[CPF_n]` |
| `email` | `[\w.+-]+@[\w-]+(\.[\w-]+)+`, pragmático, sem validar domínio | `[EMAIL_n]` |
| `aws_key` | `\bAKIA[0-9A-Z]{16}\b` | `[AWS_KEY_n]` |
| `api_key` | `\bsk-[A-Za-z0-9_-]{20,}` | `[API_KEY_n]` |
| `private_key` | `-----BEGIN [A-Z ]*PRIVATE KEY-----` até o `END` correspondente; sem `END`, até o fim do bloco de texto | `[PRIVATE_KEY_n]` |
| `password` | `password\s*=\s*` seguido do valor até espaço, aspas, `;` ou `&` (sem diferenciar maiúsculas); mantém o nome do campo | `password=[PASSWORD_n]` |

`MaskSession` é a tabela do Pedido: `valor → token` por tipo, com o contador `n` por tipo, para o mesmo valor repetido reaproveitar o token (em todas as mensagens). Ela só existe no `RequestContext`, nunca em campo estático ou singleton (Gateway sem estado). A contagem de auditoria é **por aparição** (`{"email":3}` para o mesmo e-mail três vezes); o token é que é estável.

**Ordem dentro do texto:** segredos primeiro (a chave privada contém linhas que o detector de e-mail ou de CPF não deve fatiar), depois CPF e e-mail. Cada trecho já trocado vira um token `[...]` que os detectores seguintes não casam.

**Expressões regulares:** `RegexOptions.NonBacktracking` mais `matchTimeout` (o spec exige tempo limitado por entrada). `NonBacktracking` não aceita lookarounds; as fronteiras de dígito do CPF só com dígitos ficam em código (varrer o texto, achar as sequências de dígitos e validar o tamanho 11 exato), não em regex. *Alternativa:* regex com lookbehind e `Regex.MatchTimeout`; mais simples, mas o limite de tempo vira exceção a tratar, e há texto hostil de propósito nos testes.

**Flag:** `MaskingStep` consulta `IFeatureFlags` (`SecretMasking`) a cada Pedido e passa o booleano ao `PiiMasker`. Desligada, só a coluna `secrets` do detector é pulada.

### 2. Restauração depois do Provedor, antes da Liquidação

`RestoreStep` roda logo depois de `ProviderCallStep` e troca, nos blocos de texto de `context.Response`, cada token do `MaskMap` pelo valor original. Troca por **uma só passada** com `Regex` sobre `\[[A-Z_]+_\d+\]` e consulta ao mapa (token desconhecido fica como veio), não por `string.Replace` sequencial, porque `[CPF_1]` é prefixo de `[CPF_10]` e a ordem do `Replace` corromperia a resposta. O custo e o uso já foram calculados sobre o texto mascarado em `ProviderCallStep` e não mudam. Sem streaming, só no `200`.

### 3. Auditoria: uma só gravação, no fechamento do Pedido

`audit_log` (migration `V005`):

| Coluna | Tipo | Nota |
|---|---|---|
| `tenant_id` | `text NOT NULL REFERENCES tenants (id)` | RLS |
| `request_id` | `text NOT NULL` | |
| `timestamp` | `timestamptz NOT NULL` | recebimento do Pedido (UTC) |
| `team_id` | `uuid NULL` | sem FK |
| `user_id` | `text NULL` | o `sub`, sem FK |
| `frente` | `text NULL` | `Office`, `Dev` ou nulo |
| `alias`, `provider`, `upstream_model`, `route_reason` | `text NULL` | nulos se o Pedido não chegou à Rota |
| `tokens_in`, `tokens_out` | `integer NULL` | |
| `cost_usd` | `numeric(20,10) NULL` | o liquidado |
| `status` | `text NOT NULL CHECK (status IN ('ok','bloqueado','erro','interrompido'))` | `interrompido` fica no CHECK (o doc o define) mas não é usado |
| `error_code` | `text NULL` | nulo no `ok` |
| `masked_counts` | `jsonb NOT NULL DEFAULT '{}'` | só contagens |

PK `(tenant_id, request_id, timestamp)`; índice `(tenant_id, timestamp)`. O `CHECK` de status inclui `interrompido` porque a trilha é só de insert e uma migration futura que o acrescente exigiria reescrever a restrição: melhor aceitá-lo desde já.

Segurança do banco (ADR-004), na mesma migration, com o papel dono: `ENABLE` e `FORCE ROW LEVEL SECURITY`; `CREATE POLICY ... FOR SELECT USING (tenant_id = current_setting('app.tenant_id', true))` e `... FOR INSERT WITH CHECK (...)`, **sem** política de `UPDATE` nem `DELETE` (comentário explícito na migration); `REVOKE ALL ON audit_log FROM PUBLIC, orbita_app; GRANT SELECT, INSERT ON audit_log TO orbita_app;` (`TRUNCATE` é privilégio separado e fica fora do `GRANT`); função de gatilho `audit_log_immutable()` que levanta exceção, ligada por `BEFORE UPDATE OR DELETE ... FOR EACH ROW`, por `BEFORE UPDATE OR DELETE ... FOR EACH STATEMENT` e por `BEFORE TRUNCATE ... FOR EACH STATEMENT`. O gatilho por comando foi acrescentado ao implementar: com RLS forçado e sem política de `UPDATE` e `DELETE`, o dono afeta zero linhas e o gatilho por linha nunca dispara (o comando falharia em silêncio, sem a exceção que a spec exige); o por comando dispara mesmo com zero linhas. O dono ainda consegue desabilitar o gatilho: limite declarado no ADR-004 (o papel dono não é usado em runtime).

**Quem monta a linha:** `AuditRecord` (Core), um `record` com os campos acima já em tipos do núcleo, montado a partir do `RequestContext` por `AuditRecordFactory.From(context, outcome)`. `masked_counts` vem de `context.MaskCounts`; nenhum campo guarda texto. `error_code` é o `Code` do `CanonicalError`; o texto da mensagem nunca entra.

### 4. A costura `IBudgetLedger` passa a fechar o Pedido

O doc fixa que a auditoria não é porta separada e que `Settle` leva a auditoria. A interface passa a ser:

```csharp
Task SettleAsync(ReservationRef r, decimal costUsd, AuditRecord audit, CancellationToken ct);
Task ReleaseAsync(ReservationRef r, AuditRecord audit, CancellationToken ct);
Task RecordAuditAsync(string tenantId, AuditRecord audit, CancellationToken ct); // Pedido sem Reserva
```

Cada método abre uma transação do `TenantScopedDbContextFactory` e faz, em SQL cru parametrizado, o `UPDATE` da Reserva (`WHERE state = 'open'`, como hoje) e o `INSERT` da linha, e só então o `COMMIT`. Se o `INSERT` falhar, a exceção desfaz o `UPDATE`. Os testes injetam a falha por um `DbCommandInterceptor` registrado só no `GatewayFactory`, que lança no `INSERT INTO audit_log` (por contagem de chamadas: só na primeira, ou em todas). *Alternativa recusada:* `IAuditSink` separada. Perderia a atomicidade com a Liquidação (duas transações) ou exigiria passar a conexão, e o doc já decidiu que a auditoria não é porta.

`Settle` idempotente: se a Reserva já não está `open`, o `UPDATE` não atua, mas o `INSERT` da auditoria ainda ocorre (uma linha por Pedido; um `request_id` repetido no mesmo `timestamp` violaria a PK e viraria falha de gravação, o que não acontece porque cada Pedido tem `request_id` próprio).

### 5. Fechamento do Pedido em um só ponto: `MessagePipeline.RunAsync`

Hoje o `finally` libera a Reserva e o `SettleStep` liquida. Com a auditoria, ambos passam a um único `RequestCloser.CloseAsync`, chamado por `MessagePipeline.RunAsync`, depois dos passos e antes de devolver, com este fluxo:

1. Os passos rodam (`try`); o resultado é `null` (sucesso) ou um `CanonicalError`; exceção inesperada ou cancelamento viram `provider_error` ou `client_cancelled`.
2. `CloseAsync` monta o `AuditRecord` (status por mapeamento fixo do spec) e chama:
   - sucesso com Reserva → `SettleAsync(reserva, custo, audit)`;
   - erro com Reserva → `ReleaseAsync(reserva, audit)`;
   - sem Reserva (recusado antes da Reserva, `400`, `403`, `429` de limites) → `RecordAuditAsync`.
3. **Três classes de falha na gravação**, decididas por `AuditOutcome.FailurePolicy` (função pura, testada sem banco):
   - **`200`** e **erro do Provedor** (`502`, `504`, `429 provider_rate_limited`) ou **cancelamento**: uma segunda tentativa; persistindo, `RunAsync` devolve o desfecho **original** (a resposta `200` ou o erro canônico), a Reserva vence e `AuditContingency` registra o log crítico (`audit_contingency`, só metadados, com o `error_code` original). O `AuditNotRecorded` do contexto passa a significar "a Liquidação e a auditoria não foram gravadas".
   - **Bloqueado** (`400`, `403`, `429` de limites e de orçamento; o Provedor nunca foi chamado): sem segunda tentativa, `RunAsync` devolve `CanonicalError.AuditUnavailable()` no lugar do erro original (falha fechada), e a Reserva, se houver, vence. O `503` não gera linha.
4. A classe sai do desfecho, não do local da falha: o que separa a falha fechada das demais é o Provedor ter sido chamado ou não (`context.Response` ou erro vindo do `ProviderCallStep`), porque só ali a trilha deixa de ser a única garantia de registro.
5. O cancelamento do cliente grava com `CancellationToken.None`, como a liberação de hoje; a gravação não pode ser cancelada pelo cliente que desistiu.

`SettleStep` e a liberação no `finally` saem: o passo deixa de existir, e `ReleaseIfOpenAsync` vira o ramo "erro com Reserva" de `CloseAsync`. A decisão de "ok contra não-ok" fica numa função pura `AuditOutcome.From(error, cancelled)`, testada sem banco.

**O `400` de corpo malformado** acontece no endpoint, antes do pipeline. O endpoint cria um `RequestContext` com um `MessageRequest` vazio e chama `pipeline.CloseFailedAsync(context, error)`, que usa o mesmo `CloseAsync` (e o `503` substitui o `400` se a gravação falhar). Assim o `400` passa pelo mesmo mapeamento e pela mesma regra de falha, sem uma segunda via de gravação.

**`401`:** o endpoint já devolve antes de existir `Caller`; nada muda, e o teste confirma zero linhas.

**Latência:** a gravação acontece antes de a resposta ser devolvida (a auditoria precisa estar commitada para a falha fechada fazer sentido). É uma transação curta e já existia uma para a Liquidação; o ganho de segurança vale o custo.

### 6. Falha fechada contra tentativa extra: quando repetir

A regra segue a pergunta "o Provedor foi chamado?". Se **não**, a trilha é a única garantia de registro e o Gateway falha fechado (`503 audit_unavailable`), sem repetir: o pedido já vai falhar e prender o cliente à espera de um banco que não responde só piora. Se **sim** (`200`, `502`, `504`, `429 provider_rate_limited`, cancelamento), o Provedor pode ter cobrado a chamada, e trocar o erro real por `503` esconderia o `504` do cliente, o faria refazer o pedido e pagar duas vezes; por isso há uma segunda tentativa e, persistindo a falha, o desfecho original e a contingência. A pausa entre as tentativas é curta e configurável em `Orbita:Audit` (`RetryDelay`, padrão 0 ms nos testes e 50 ms em produção, via `TimeProvider.Delay`), validada na inicialização (não negativa).

*Alternativa recusada:* falhar fechado em todo desfecho que não é `200` (a primeira versão deste plano). Mais simples de explicar, mas um banco de auditoria fora derrubaria também o erro real do Provedor e, na prática, o Gateway inteiro.

### 7. Log do pedido

O log estruturado do `Messages` passa a incluir `masked_cpf`, `masked_email`, `masked_aws_key`, `masked_api_key`, `masked_private_key` e `masked_password` (inteiros; zero quando não houve) e `audit_status`. Nunca o valor nem o token. O teste do log (padrão de `2.7` da change anterior) procura trechos do prompt, do CPF e do e-mail no texto do log e não deve achar nenhum.

### 8. Quem lê o que na auditoria (nesta change)

O papel da aplicação tem `SELECT` e o RLS tem política de leitura, mas **não há endpoint de leitura** (a consulta é da `gateway-admin`). Os testes leem pela conexão do papel da aplicação com o tenant definido (como `RlsTests`). Por isso a regra "todo endpoint que lê dados de Tenant tem isolamento" não gera cenário novo de API; o isolamento da tabela é teste de banco, no estilo de `BudgetSchemaTests`.

## Risks / Trade-offs

- **O Mascaramento é por padrão, não à prova de tudo.** Regex acha o formato, não o sentido: um CPF escrito por extenso, com espaços ou separado por quebra de linha passa. Declarado no documento de arquitetura; o escopo é "CPF e e-mail" do desafio.
- **Falso positivo de CPF formatado.** Mascarar a mais é aceito (decisão do doc).
- **Token que o modelo reescreve.** Se o modelo devolver `[CPF 1]` ou outra grafia, a restauração não casa e o Usuário vê o token. Aceito; os evals (`quality-evals`) medem a reidentificação.
- **Contingência sem alerta real.** Sem a observabilidade, "alerta" é o log crítico com `audit_contingency`. A `gateway-observability` liga um contador a esse marcador.
- **Custo duplo do fechamento.** Uma transação a mais por Pedido sem Reserva (`RecordAuditAsync`); os Pedidos barrados são os baratos, então o impacto é aceitável no MVA.
- **Auditoria fora derruba só os bloqueios.** É a falha fechada que o ADR-004 aceita, restrita ao Pedido em que o Provedor não foi chamado: a disponibilidade do banco de auditoria passa a ser a dos Pedidos recusados, mas não a dos atendidos nem dos que falharam no Provedor. O custo é um registro a menos na trilha para `502`/`504` quando o banco de auditoria cai, coberto só pelo log de contingência.
- **A trilha só existe para quem tem `tenant_id`.** O `401` fica só em métrica e log (a observabilidade cuida).

## Migration Plan

`V005__audit.sql` roda com o papel dono no serviço `migrate` e é só aditiva (tabela nova); reaplicar não falha por checksum. Nenhum dado existente muda. Para voltar atrás, uma migration `V006` descarta a tabela (não há dado de produção no MVA). O `docker compose up` e o serviço `tests` já aplicam as migrations antes do Gateway.

## Decisões tomadas na revisão (antes abertas)

1. **Contagem por aparição**, não por valor distinto (`{"email":3}` para o mesmo e-mail três vezes). O número dimensiona a exposição (quantos trechos de dado pessoal passaram pelo Gateway); por valor distinto exigiria guardar o conjunto de valores, perto demais de gravar o dado. O token continua estável dentro do Pedido.
2. **Mascarar todas as mensagens, inclusive as do papel `assistant` do histórico.** O Provedor lê o histórico inteiro; mascarar só o `user` deixaria passar o dado que uma resposta anterior continha. O cliente reenvia o histórico já restaurado e ele é mascarado de novo: a numeração segue a ordem de aparição no Pedido, então o mesmo texto gera os mesmos tokens (teste de determinismo entre dois turnos).
3. **Bloco de chave privada sem `END`: mascarar até o fim do bloco de texto.** Errar para o lado de mascarar a mais é mais barato que vazar uma chave, e `END` ausente quase sempre é texto truncado. Custo aceito: uma frase que cite o `BEGIN` sem ser chave mascara o resto do bloco (só perde qualidade da resposta).
4. **Contingência da auditoria: só log crítico com `audit_contingency`.** Sem fila, arquivo ou buffer local (o Gateway é sem estado). O log leva `request_id`, `tenant_id`, `team_id`, `user_id`, Alias, `tokens_in`, `tokens_out`, custo, `error_code` original e o motivo da falha de gravação, e é a única fonte para reconciliar. Como a Liquidação e a auditoria falham juntas, o custo desse Pedido **também não entra no gasto** (a Reserva vence); o documento de arquitetura declara isso. No MVA o "alerta" é esse log; o contador e o alerta reais vêm com `gateway-observability`.
5. **Falha da auditoria em três classes (decisão de negócio):** bloqueado falha fechado com `503`; `200` e erro do Provedor tentam de novo e devolvem o desfecho original.

Itens 1 a 5 e as decisões novas da proposta (`audit_unavailable`, `error_code`, tipos de ocorrência, `timestamp`) ficam registrados em `docs/decisoes-mva.md` na tarefa 0.1, onde a Sabrina os confirma.
