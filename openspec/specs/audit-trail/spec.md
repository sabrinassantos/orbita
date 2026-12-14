# audit-trail Specification

## Purpose

Define a **Trilha de auditoria**: uma linha por Pedido, só de insert, sem conteúdo, com a imutabilidade garantida pelo banco (ADR-004), a gravação na mesma transação da Liquidação e o comportamento quando a gravação falha. Atende às histórias 3, 4 e 5 da proposta.

## Requirements

### Requirement: Todo Pedido autenticado com tenant_id gera uma linha
Atende à história 3. O Gateway SHALL gravar uma linha em `audit_log` para todo Pedido que passou pela autenticação e tem `tenant_id`, inclusive os recusados (`400`, `403`, `429`) e os que falham no Provedor (`502`, `504`). `team_id` e `user_id` SHALL ser anuláveis (por exemplo, no `403 user_not_provisioned`). O `401` SHALL NOT gerar linha. `GET /v1/models` e `GET /v1/usage` não são Pedidos de modelo e SHALL NOT gerar linha.

#### Scenario: Pedido atendido
- **WHEN** Ana envia um pedido válido
- **THEN** há uma linha com o `request_id` da resposta, o `tenant_id` `vertice`, o `user_id` de Ana, a Equipe dela e status `ok`

#### Scenario: Pedido recusado
- **WHEN** Ana envia `model: orbita-premium` com Plano básico
- **THEN** há uma linha com status `bloqueado` e `error_code` `alias_not_allowed`

#### Scenario: Corpo malformado
- **WHEN** Ana envia um corpo que não é JSON
- **THEN** a resposta é `400` e há uma linha `bloqueado` com `error_code` `invalid_request`, sem Alias, Provedor nem Rota

#### Scenario: Usuário não provisionado
- **WHEN** um token válido de `vertice` traz um `sub` sem linha na tabela de usuários
- **THEN** há uma linha com `team_id` e `user_id` nulos, `tenant_id` `vertice` e `error_code` `user_not_provisioned`

#### Scenario: Sem autenticação
- **WHEN** o pedido chega sem token ou com token inválido
- **THEN** a resposta é `401` e nenhuma linha é gravada

#### Scenario: Erro do Provedor
- **GIVEN** o Simulated falhando com `provider_error`
- **WHEN** Ana envia um pedido válido
- **THEN** a resposta é `502` e há uma linha com status `erro`, `error_code` `provider_error` e Alias, Provedor e Rota preenchidos

#### Scenario: Pedido barrado antes da Reserva
- **WHEN** o rate limit de Ana barra o pedido
- **THEN** há uma linha `bloqueado` com `error_code` `rate_limited`, e não existe Reserva para ele

### Requirement: A linha tem os campos do ADR-004 e não tem conteúdo
Atende à história 3. A linha SHALL conter `request_id`, `tenant_id`, `team_id`, `user_id` (o `sub`), a Frente (nula para `sem_frente`), `timestamp` (UTC, o recebimento do Pedido), o Alias de modelo resolvido, o Provedor, o modelo no Provedor, o motivo da Rota, `tokens_in`, `tokens_out`, o custo em USD, o status (`ok`, `bloqueado` ou `erro`), o `error_code` (nulo no `ok`) e a contagem de ocorrências mascaradas por tipo. Os campos que não se aplicam (por exemplo, tokens num `400`) SHALL ser nulos. A linha SHALL NOT conter o prompt, a resposta, o valor mascarado nem texto de mensagem de erro.

#### Scenario: Campos de um pedido atendido
- **GIVEN** Bruno com `model: orbita-auto`, um prompt longo e o Simulated devolvendo 120 tokens de entrada e 40 de saída
- **WHEN** o pedido é atendido
- **THEN** a linha traz o Alias final da Rota, o Provedor `simulated`, o modelo do Catálogo, o motivo `prompt_longo`, `tokens_in` 120, `tokens_out` 40 e o custo calculado pelo núcleo com os preços do Catálogo

#### Scenario: Frente
- **WHEN** o token tem `azp` `orbita-office` e depois outro com `azp` fora da tabela
- **THEN** a primeira linha traz a Frente `Office` e a segunda traz Frente nula

#### Scenario: Ocorrências mascaradas
- **WHEN** o Pedido tinha dois CPFs e um e-mail
- **THEN** a linha traz `{"cpf":2,"email":1}` e nenhuma coluna da linha contém o texto, o CPF ou o e-mail

#### Scenario: Conteúdo ausente
- **WHEN** um pedido com texto reconhecível ("segredo-do-teste-123") é atendido e outro é recusado
- **THEN** nenhuma coluna das duas linhas, lida como texto, contém esse trecho

### Requirement: Status e código de erro seguem o desfecho
Atende à história 3. O status SHALL ser `ok` para `200`; `bloqueado` para `400`, `403` e `429` que não seja `provider_rate_limited`; e `erro` para `5xx`, `429 provider_rate_limited` e cancelamento do cliente (`error_code` `client_cancelled`). O status `interrompido` SHALL NOT ser usado no MVA (só existe com streaming).

#### Scenario: Mapeamento
- **WHEN** ocorrem `400 unknown_model`, `429 budget_exceeded`, `429 provider_rate_limited`, `504 provider_timeout` e um cancelamento
- **THEN** os status gravados são `bloqueado`, `bloqueado`, `erro`, `erro` e `erro`

### Requirement: A Liquidação e a linha de auditoria entram na mesma transação
Atende às histórias 3 e 5. Para o Pedido com Reserva, o Gateway SHALL gravar a Liquidação (ou a liberação) e a linha de auditoria na mesma transação, sob o RLS do Tenant, uma única vez, depois do desfecho. A linha SHALL NOT ser gravada antes e completada depois. Se uma das duas gravações falhar, a transação SHALL ser desfeita e nenhuma das duas SHALL existir.

#### Scenario: Atomicidade
- **GIVEN** uma falha injetada no insert da auditoria de um pedido atendido
- **WHEN** a gravação é tentada
- **THEN** a Reserva continua em aberto (nenhum gasto liquidado) e não há linha

#### Scenario: Sucesso das duas
- **WHEN** um pedido atendido é fechado
- **THEN** o gasto liquidado e a linha existem, e o custo da linha é igual ao liquidado

#### Scenario: Liberação com auditoria
- **GIVEN** o Simulated falhando com `provider_error` depois da Reserva
- **WHEN** o pedido termina
- **THEN** a Reserva está liberada e a linha de status `erro` existe, gravadas juntas

### Requirement: A trilha é imutável para a aplicação, garantida pelo banco
Atende à história 4. O papel da aplicação SHALL ter só `INSERT` e `SELECT` em `audit_log`, não SHALL ser dono da tabela nem superusuário; `UPDATE`, `DELETE` e `TRUNCATE` SHALL ser negados a ele. Gatilhos `BEFORE UPDATE OR DELETE` (por linha e por comando) e `BEFORE TRUNCATE` (por comando) SHALL levantar exceção, mesmo quando o RLS deixa zero linhas para o comando, de modo que o papel dono também seja bloqueado. A tabela SHALL ter `tenant_id` com RLS forçado e políticas só para `SELECT` e `INSERT`.

#### Scenario: Papel da aplicação
- **WHEN** a conexão do papel da aplicação tenta `UPDATE`, `DELETE` e `TRUNCATE` em `audit_log`
- **THEN** cada comando falha com erro de permissão

#### Scenario: Papel dono
- **WHEN** a conexão do papel dono tenta `UPDATE`, `DELETE` e `TRUNCATE`
- **THEN** cada comando falha com a exceção do gatilho

#### Scenario: Política de UPDATE e DELETE ausente
- **WHEN** o catálogo do banco é consultado
- **THEN** `audit_log` tem RLS habilitado e forçado e só políticas para `SELECT` e `INSERT`

#### Scenario: A aplicação não desfaz o REVOKE
- **WHEN** o papel da aplicação tenta `GRANT UPDATE ON audit_log TO orbita_app`
- **THEN** o comando falha, porque o papel não é dono

#### Scenario: Migration
- **WHEN** as migrations são aplicadas de novo sobre um banco já migrado
- **THEN** a `V005` não reaplica e não falha

### Requirement: A trilha tem isolamento entre Tenants
Atende à história 4. O Gateway SHALL gravar e ler `audit_log` sempre com o `tenant_id` definido na transação (ADR-002). Um Tenant SHALL NOT ler nem gravar linha de outro Tenant. Sem `tenant_id` definido na conexão, a leitura SHALL devolver zero linhas.

#### Scenario: Leitura entre Tenants
- **GIVEN** linhas de `vertice` e de `acme`
- **WHEN** a conexão tem `app.tenant_id` `vertice`
- **THEN** só as linhas de `vertice` são visíveis

#### Scenario: Gravação em outro Tenant
- **WHEN** a conexão de `vertice` tenta inserir uma linha com `tenant_id` `acme`
- **THEN** o RLS recusa o insert

#### Scenario: Conexão sem tenant
- **WHEN** a conexão não define `app.tenant_id`
- **THEN** a consulta devolve zero linhas, também numa conexão reaproveitada que serviu outro Tenant antes

### Requirement: Falha ao gravar a auditoria do Pedido bloqueado é fechada
Atende à história 5. Se a gravação falhar num Pedido bloqueado (`400`, `403` ou `429` de limites ou de orçamento, ou seja, o Provedor nunca foi chamado), o Gateway SHALL devolver `503 audit_unavailable` no lugar do desfecho original, sem tentar de novo e sem Reserva presa (a Reserva, se existir, vence sozinha). O `503` SHALL NOT gerar linha.

#### Scenario: Pedido recusado com a auditoria fora
- **GIVEN** uma falha injetada na gravação da auditoria
- **WHEN** Ana envia `model: orbita-premium` com Plano básico
- **THEN** a resposta é `503` com `error.code: audit_unavailable`, o Simulated registra zero chamadas e a gravação não é tentada uma segunda vez

#### Scenario: Pedido barrado por limite com a auditoria fora
- **GIVEN** o rate limit de Ana esgotado e uma falha injetada na gravação
- **WHEN** ela envia um novo pedido
- **THEN** a resposta é `503 audit_unavailable`, e não `429 rate_limited`

### Requirement: Falha ao gravar a auditoria de um Pedido atendido não perde a resposta
Atende à história 5. Se a gravação falhar num `200`, o Gateway SHALL tentar mais uma vez. Persistindo a falha, SHALL devolver a resposta `200`, deixar a Reserva vencer e liberar o saldo, e SHALL registrar no log estruturado, em nível crítico e com o marcador `audit_contingency`, só metadados (`request_id`, `tenant_id`, `team_id`, `user_id`, Alias, tokens, custo, `error_code` e motivo da falha) e nenhum conteúdo. O Gateway SHALL NOT guardar a contingência em fila, arquivo ou memória; como a Liquidação e a auditoria falham juntas, o custo desse Pedido SHALL NOT entrar no gasto.

#### Scenario: A segunda tentativa funciona
- **GIVEN** uma falha injetada só na primeira gravação
- **WHEN** um pedido válido é atendido
- **THEN** a resposta é `200`, há uma linha e não há registro de contingência

#### Scenario: Falha persistente
- **GIVEN** uma falha injetada em todas as gravações
- **WHEN** um pedido válido é atendido
- **THEN** a resposta é `200`, não há linha, a Reserva deixa de contar depois da validade, o gasto do mês não inclui o custo do pedido e o log traz `audit_contingency` com os metadados (inclusive tokens e custo) e sem texto do prompt nem da resposta

### Requirement: Falha ao gravar a auditoria de um Pedido que chamou o Provedor e falhou devolve o erro original
Atende à história 5. Se a gravação falhar num Pedido que chamou o Provedor e terminou em `502`, `504`, `429 provider_rate_limited` ou cancelamento do cliente, o Gateway SHALL tentar mais uma vez. Persistindo a falha, SHALL devolver o erro original (nunca `503 audit_unavailable`), deixar a Reserva vencer e liberar o saldo, e SHALL registrar a contingência nos mesmos termos do `200` (`audit_contingency`, só metadados, com o `error_code` original).

#### Scenario: Erro do Provedor com a gravação falhando só na primeira vez
- **GIVEN** o Simulated falhando com `provider_error` e uma falha injetada só na primeira gravação
- **WHEN** o pedido é enviado
- **THEN** a resposta é `502 provider_error`, há uma linha `erro` e não há registro de contingência

#### Scenario: Erro do Provedor com a auditoria fora
- **GIVEN** o Simulated falhando com `provider_error` e uma falha injetada em todas as gravações
- **WHEN** o pedido é enviado
- **THEN** a resposta é `502 provider_error` (não `503`), não há linha, a Reserva deixa de contar assim que vence e o log traz `audit_contingency` com `error_code` `provider_error` e sem conteúdo

#### Scenario: Timeout do Provedor com a auditoria fora
- **GIVEN** o Simulated falhando com `provider_timeout` e a gravação falhando em todas as tentativas
- **WHEN** o pedido é enviado
- **THEN** a resposta é `504 provider_timeout`

### Requirement: A trilha não cria estado nem depende de ordem entre instâncias
Atende às histórias 3 e 5. A linha SHALL ser gravada pela instância que atendeu o Pedido, sem contador, fila ou buffer em memória entre Pedidos. A chave primária SHALL incluir `timestamp` e a tabela SHALL ter índice `(tenant_id, timestamp)`.

#### Scenario: Duas instâncias
- **WHEN** duas instâncias do Gateway sobre o mesmo banco atendem pedidos em paralelo
- **THEN** cada pedido tem exatamente uma linha, e o índice `(tenant_id, timestamp)` existe
