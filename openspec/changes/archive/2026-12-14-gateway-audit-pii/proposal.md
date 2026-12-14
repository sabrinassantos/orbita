# Proposal

## Why

O desafio exige "mascarar dados pessoais (CPF e e-mail) antes de enviar o pedido ao modelo" e uma trilha de auditoria. Hoje o Gateway (changes 1 a 3b) autentica, roteia, limita e gasta orçamento, mas **o texto do Pedido chega ao Provedor como o Usuário o escreveu** (um CPF colado numa ata vai direto para a Anthropic) e **nenhum Pedido deixa registro**: o pedido bloqueado só aparece no log, e a Liquidação roda em transação própria, sem linha de auditoria. Esta change (4 de 8) fecha as duas lacunas: o **Mascaramento** de CPF, e-mail e segredos de código antes do Provedor, com a troca desfeita na resposta, e a **Trilha de auditoria** imutável do ADR-004, com a Liquidação e a linha de auditoria na mesma transação.

## What Changes

- **Mascaramento (PII e segredos)** no núcleo, entre a validação e a Rota (o estimador, a Rota e a Reserva passam a ler o texto já mascarado):
  - CPF **formatado** (`123.456.789-00`) é mascarado sempre; CPF **só com dígitos** só se os dígitos verificadores forem válidos; e-mail sempre.
  - Segredos de código (`AKIA...`, `sk-...`, bloco `-----BEGIN ... PRIVATE KEY-----`, `password=`) atrás da flag `SecretMasking` (ligada por padrão). Desligada, CPF e e-mail seguem mascarados.
  - Cada ocorrência vira um token estável dentro do Pedido (`[CPF_1]`, `[EMAIL_1]`); o mesmo valor repetido reaproveita o token. O mapa vive só em memória durante o Pedido.
  - Resposta sem streaming: o Gateway desfaz a troca, para qualquer Provedor, sem opção por Tenant. O token que o modelo inventar (sem entrada no mapa) fica como veio.
  - Bloco que não é texto continua `400 unsupported_content` (já existe).
- **Trilha de auditoria** (`audit_log`, migration `V005`): uma linha por Pedido autenticado com `tenant_id`, inclusive os bloqueados e os `400`; o `401` não é auditado. Só insert; sem conteúdo.
  - **Imutável pelo banco** (ADR-004): papel da aplicação com só `INSERT` e `SELECT`; gatilhos `BEFORE UPDATE OR DELETE` e `BEFORE TRUNCATE`; RLS forçado com política só de `SELECT` e `INSERT`.
  - **Liquidação e linha de auditoria na mesma transação.** A costura `IBudgetLedger` passa a receber o registro de auditoria em `SettleAsync` e `ReleaseAsync`, e ganha `RecordAuditAsync` para o Pedido que não chegou a reservar.
  - **Falha na gravação, em três classes:** (1) Pedido bloqueado (`400`, `403`, `429` de limites e de orçamento), em que o Provedor nunca foi chamado, falha com `503 audit_unavailable` (falha fechada, sem nova tentativa); (2) Pedido `200` tenta mais uma vez e, persistindo a falha, devolve a resposta; (3) Pedido que chamou o Provedor e falhou (`502`, `504`, `429 provider_rate_limited`) ou foi cancelado tenta mais uma vez e, persistindo a falha, devolve o **erro original**. Em (2) e (3) a Reserva vence sozinha e o Gateway grava o registro de contingência no log estruturado (só metadados) com alerta.
  - Campos: `request_id`, `tenant_id`, `team_id`, `user_id`, Frente, `timestamp`, alias, Provedor, modelo no Provedor, motivo da Rota, `tokens_in`, `tokens_out`, custo, status (`ok`, `bloqueado`, `erro`) e contagem de ocorrências mascaradas por tipo.
- **Pipeline:** novo passo de Mascaramento e passo de restauração da resposta; o fechamento do Pedido (Liquidação ou liberação mais auditoria) sai do `SettleStep` e do `finally` do pipeline para um só ponto, que cobre erro, exceção e cancelamento. O endpoint registra também o `400` de corpo malformado, que hoje acontece antes do pipeline.
- **Log do pedido** ganha a contagem de ocorrências mascaradas (nunca o valor nem o trecho).
- **Banco:** `V005__audit.sql` (tabela, índice, RLS, gatilhos, privilégios).

## Decisões de `docs/decisoes-mva.md` que a change implementa

- "Mascaramento (PII e segredos)" (seção inteira, exceto a restauração no streaming, que fica fora do MVA) e a flag `SecretMasking` ("Preparação para escalar", detalhes).
- "Trilha de auditoria" (seção inteira): imutabilidade pelo banco, campos, quais Pedidos geram linha, falha na gravação, `timestamp` na chave primária, índice `(tenant_id, timestamp)`. ADR-004.
- "Plano, cota e orçamento": a Liquidação e a auditoria na mesma transação ("até a change `gateway-audit-pii`, a Liquidação roda em transação própria"), e o status `erro` quando o Provedor falha.
- "Isolamento entre tenants" (RLS forçado em toda tabela) e a regra de nunca gravar conteúdo.
- "Preparação para escalar": a costura `IBudgetLedger` com "Settle com a auditoria na mesma transação"; a auditoria não é porta separada.
- "Modelos e catálogo"/"Roteamento": o estimador único passa a ler o texto já mascarado ("caracteres do texto já mascarado").

**Decisões novas desta change (a registrar em `docs/decisoes-mva.md` ao aplicar):**

| Decisão | Por quê |
|---|---|
| Código `503 audit_unavailable`, só para o Pedido bloqueado | O doc cita `503` para falha de gravação, sem o código. Erros têm código estável e a borda traduz. |
| Falha da auditoria em três classes: **bloqueado** (`400`, `403`, `429` de limites e de orçamento) falha fechado com `503 audit_unavailable`, sem nova tentativa; **`200`** e **erro do Provedor** (`502`, `504`, `429 provider_rate_limited`, mais cancelamento) tentam mais uma vez e, persistindo, devolvem a resposta ou o erro **originais** e gravam a contingência | O doc só distingue "bloqueado" de "já atendido" e não diz nada do `502`/`504`. Só o bloqueado tem a trilha como única garantia de registro (o Provedor não foi chamado, nada se perde). Quando o Provedor foi acionado, trocar o erro real por `503` esconde do cliente que o Provedor estourou o tempo, o faz refazer e pagar duas vezes, e transforma a queda de um componente secundário em indisponibilidade total. **Decisão de negócio: a Sabrina fecha em `docs/decisoes-mva.md` ao revisar a proposta; até lá vale esta.** |
| Status: `ok` (`200`), `bloqueado` (`400`, `403`, `429` que não seja do Provedor) e `erro` (`5xx`, `429 provider_rate_limited`, cancelamento). `interrompido` não é usado (só existe com streaming) | O doc lista os quatro status sem mapear os códigos. |
| Coluna `error_code` (código canônico, nulo no `ok`) além dos campos do doc | Sem ela, `bloqueado` não diz por quê, e a consulta do `tenant_admin` (`gateway-admin`) e a investigação ficam cegas. Só metadado estável, sem texto de mensagem. |
| Tipos de ocorrência: `cpf`, `email`, `aws_key`, `api_key`, `private_key`, `password`; contagem guardada como `jsonb` (`{"cpf":2}`) | O doc diz "por tipo" sem listar. Os tokens seguem os tipos (`[CPF_1]`, `[AWS_KEY_1]`). |
| `timestamp` é o instante em que o Gateway recebeu o Pedido (UTC); chave primária `(tenant_id, request_id, timestamp)` | O doc exige `timestamp` na chave; o recebimento é o que ordena a trilha e não muda com a duração do Provedor. |
| `team_id` e `user_id` sem chave estrangeira; só `tenant_id` referencia `tenants` | A trilha imutável não pode impedir a evolução de usuários e equipes (Fase 1). O `user_id` é o `sub` opaco. |
| Contagem de ocorrências por aparição, e Mascaramento de todas as mensagens (inclusive `assistant` do histórico) | O número mede a exposição sem guardar o conjunto de valores; o Provedor lê o histórico inteiro. |
| Bloco de chave privada sem `END` é mascarado até o fim do bloco de texto | Mascarar a mais é mais barato que vazar chave; `END` ausente quase sempre é texto truncado. |
| Contingência da auditoria é só log crítico `audit_contingency` com metadados, sem fila nem arquivo; o custo do Pedido fica fora do gasto e da trilha | O Gateway é sem estado; o log é a fonte de reconciliação. O alerta real vem na `gateway-observability`. |
| Liberação (`ReleaseAsync`) também grava a auditoria na mesma transação | O doc só cita a Liquidação; sem isso o Pedido com erro teria Reserva liberada e linha ausente, ou o inverso. |
| Falha da auditoria do `200` não vira `audit_not_recorded` em log: a Liquidação e a auditoria falham juntas e a Reserva vence | Consequência de estarem na mesma transação; substitui o limite declarado na change 3b. |

## Fora de escopo e por quê

| Item | Por quê |
|---|---|
| Restauração dos tokens no streaming (buffer de tokens partidos) | Streaming fora do MVA; Fase 1 (decisão do doc). |
| Consulta da auditoria pelo `tenant_admin`, com filtros e `404` de outro Tenant | Change `gateway-admin`, primeiro corte do prazo. Aqui a tabela tem o `SELECT` e o RLS, sem endpoint. O ponto em aberto de `cross_tenant_access` contra `not_found` continua para ela (ver "Isolamento entre tenants"). |
| Métricas OpenTelemetry e alerta de verdade da contingência | Change `gateway-observability`. Aqui o "alerta" é o log de nível crítico com marcador estável, que a observabilidade liga a um contador. |
| Cópia externa com bloqueio de escrita, prova de adulteração, política de retenção e expurgo | Fase 1 (ADR-004). O limite (superusuário e DBA ainda alteram) vai para o documento de arquitetura. |
| Particionar a tabela de auditoria | Gatilho da tabela de reforços: acima de 100 milhões de linhas. A chave com `timestamp` já deixa o caminho aberto. |
| Mascarar nomes, endereços, telefones e outros dados pessoais | O desafio pede CPF e e-mail; o resto é evolução (Fase 2). |
| Mascarar `tools` e definições de ferramenta | `tools` não é encaminhado ao Provedor no MVA (só serve de sinal da Rota). |
| Eventos de segurança (tentativas negadas) na trilha | Fase 1, conforme "Isolamento entre tenants". |
| Streaming, idempotência, circuit breaker | Já fora do MVA ou da Fase 1/3; sem mudança. |

## Histórias de usuário

1. **Como membro, quero que meu CPF e meu e-mail não cheguem ao Provedor e mesmo assim receber a resposta com os meus dados no lugar, para usar o Office com atas reais sem expor dados pessoais.**
   - CPF formatado é mascarado sempre; só dígitos, apenas com dígitos verificadores válidos; e-mail sempre. O Provedor (Simulated) só vê `[CPF_1]` e `[EMAIL_1]`.
   - A resposta `200` volta com os valores originais no lugar dos tokens; o mesmo valor repetido usa o mesmo token.
   - O estimador, a Rota e a Reserva leem o texto mascarado.
2. **Como desenvolvedor, quero que chaves e senhas coladas num diff não vão para o Provedor, para usar o `orbita review` sem vazar segredo.**
   - `AKIA...`, `sk-...`, bloco de chave privada e `password=` são mascarados com `SecretMasking` ligada; desligada, só eles deixam de ser mascarados, e CPF e e-mail seguem sempre mascarados.
3. **Como operação da Órbita, quero uma linha de auditoria por Pedido, com metadados e sem conteúdo, para saber quem gastou o quê e com qual Rota.**
   - Todo Pedido autenticado com `tenant_id` gera linha, inclusive `400`, `403`, `429` e `502`; o `401` não. Os campos são os do ADR-004 mais `error_code`.
   - Nem o prompt, nem a resposta, nem o valor mascarado são gravados; só a contagem por tipo.
   - A Liquidação e a linha de auditoria entram na mesma transação (ou as duas, ou nenhuma).
4. **Como `tenant_admin` (e como operação), quero que a trilha não possa ser alterada pela aplicação nem por engano, para confiar nela numa investigação.**
   - Com o papel da aplicação, `UPDATE`, `DELETE` e `TRUNCATE` falham; com o papel dono, os gatilhos também bloqueiam.
   - O RLS só tem política de `SELECT` e `INSERT`; um Tenant não lê nem grava linha de outro.
5. **Como operação da Órbita, quero que falha ao gravar a auditoria nunca deixe um Pedido bloqueado sem rastro nem faça o Usuário perder uma resposta já paga, para a trilha ser confiável sem punir o cliente.**
   - Pedido bloqueado (Provedor não chamado): `503 audit_unavailable`, sem nova tentativa e sem Reserva presa.
   - Pedido `200`: uma segunda tentativa; persistindo, resposta `200`, Reserva vence e libera o saldo, e o log de contingência (só metadados) é emitido.
   - Pedido com erro do Provedor ou cancelado: uma segunda tentativa; persistindo, o cliente recebe o erro original (`502`, `504` ou `429 provider_rate_limited`), não `503`, com a mesma contingência.

## Capabilities

### New Capabilities
- `pii-masking`: detecção e troca de CPF, e-mail e segredos por tokens, validação dos dígitos do CPF, restauração na resposta sem streaming, flag `SecretMasking` e a regra de que o texto mascarado é o que chega ao Provedor e ao estimador.
- `audit-trail`: tabela `audit_log`, imutabilidade pelo banco, RLS, campos, quais Pedidos geram linha, mapeamento de status, transação única com a Liquidação, falha fechada e contingência.

### Modified Capabilities
- `budget-enforcement`: a Liquidação (e a liberação) passam a ser gravadas na mesma transação da linha de auditoria; "Falha libera a Reserva" ganha a auditoria do desfecho.
- `request-routing`: o estimador único passa a ler o texto já mascarado, e a Rota guardada é a que vai para a linha de auditoria (deixa de ser só "no contexto do pedido").
- `gateway-messages`: o `200` devolve a resposta com os tokens restaurados; todo `400` autenticado, inclusive corpo malformado, gera auditoria; `503 audit_unavailable` entra na lista de erros canônicos.

## Impact

- **Código:** `Orbita.Gateway.Core` (tipos e passo do Mascaramento, `AuditRecord`, `AuditOutcome`, novo erro canônico, fechamento do Pedido no `MessagePipeline`, assinatura de `IBudgetLedger`), `Orbita.Gateway.Data` (`BudgetLedger` grava Liquidação ou liberação e auditoria numa transação; entidade e mapeamento de `audit_log`), `Orbita.Gateway.Api` (tradução de `503 audit_unavailable`, auditoria do `400` de corpo malformado, log com contagem mascarada), `Orbita.Providers.Simulated` (sem mudança de contrato; os testes leem o que ele recebeu).
- **Banco:** `db/migrations/V005__audit.sql`. O `docker compose` já aplica as migrations com o papel dono.
- **Configuração:** nenhuma opção nova obrigatória; `SecretMasking` já existe em `FeatureManagement`.
- **Testes:** unitários do detector (CPF, e-mail, segredos, validador de dígitos, tokens estáveis, restauração); integração contra Postgres real (linha por Pedido e por tipo de desfecho, imutabilidade com os dois papéis, RLS, falha de gravação com retry e contingência, Liquidação e auditoria atômicas, ausência de conteúdo na linha e no log, Simulated recebendo só tokens); teste de arquitetura (Core sem EF Core, Npgsql nem provedor) segue verde. Nenhum endpoint novo lê dados de Tenant, então não há cenário de isolamento de API novo; o isolamento da tabela é teste de banco.
- **Documentação:** `docs/decisoes-mva.md` (decisões novas acima; remover "até a change `gateway-audit-pii`"), `GLOSSARY.md` (se `Ocorrência mascarada` for útil na revisão) e `AI-LOG.md` ao fim.
- **Fixtures:** CPFs sintéticos com dígitos verificadores válidos, gerados pelo teste, e e-mails em `example.com` (AGENTS.md).
- **Pontos em aberto:** nenhum. As decisões da revisão estão em "Decisões tomadas na revisão" em `design.md` e na tabela acima; a Sabrina as confirma ao fechar `docs/decisoes-mva.md` (tarefa 0.1).
