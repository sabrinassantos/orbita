# usage-meter Specification

## Purpose

Define o `GET /v1/usage`, que devolve ao Usuário autenticado o consumo do mês corrente contra a Cota e o Teto da equipe, para o medidor do Office e do Dev. Atende à história 5 da proposta.

## Requirements

### Requirement: GET /v1/usage devolve o consumo do mês do próprio Usuário
Atende à história 5. O Gateway SHALL responder `GET /v1/usage` a um Usuário autenticado e provisionado com o mês corrente (início e fim em UTC) e, para a Cota e para o Teto da equipe, o gasto liquidado em USD, o valor das Reservas vigentes em USD, o limite em USD e o percentual inteiro de `(gasto + reservado) / limite`. A Cota SHALL refletir só o Usuário; o Teto da equipe SHALL refletir todos os Usuários da Equipe.

#### Scenario: Consumo depois de um pedido
- **GIVEN** Ana sem consumo no mês
- **WHEN** ela envia um pedido que custa 0,0010 USD e consulta `GET /v1/usage`
- **THEN** `quota.spent_usd` e `team_cap.spent_usd` são 0,0010, `quota.limit_usd` é a Cota do Plano básico e `team_cap.limit_usd` é o Teto da Equipe

#### Scenario: Consumo de um colega só entra no Teto
- **GIVEN** outro Usuário da Equipe de Ana com consumo de 0,0020 USD
- **WHEN** Ana consulta
- **THEN** `quota.spent_usd` não inclui o colega e `team_cap.spent_usd` inclui

#### Scenario: Reserva em andamento
- **GIVEN** um pedido de Ana em andamento
- **WHEN** ela consulta
- **THEN** `reserved_usd` traz o valor da Reserva e `spent_usd` ainda não

#### Scenario: Percentual
- **GIVEN** gasto e reservado somando 25% da Cota
- **WHEN** Ana consulta
- **THEN** `quota.percent` é 25

#### Scenario: Mês novo
- **WHEN** o relógio de teste passa para o mês seguinte
- **THEN** o gasto e o percentual voltam a zero e o período mostra o novo mês

### Requirement: A consulta não gasta orçamento nem tem efeito colateral
Atende à história 5. `GET /v1/usage` SHALL NOT criar Reserva, SHALL NOT chamar o Provedor e SHALL NOT contar no rate limit nem no limite de simultâneos.

#### Scenario: Muitas consultas
- **WHEN** Ana consulta `GET /v1/usage` dez vezes seguidas com o rate limit em 3 por minuto
- **THEN** todas as respostas são `200`

### Requirement: Autenticação e Usuário provisionado
Atende à história 5. `GET /v1/usage` SHALL exigir token válido, aceito por `Authorization: Bearer` e por `x-api-key`, e Usuário provisionado no Tenant do token.

#### Scenario: Sem token
- **WHEN** a consulta chega sem token
- **THEN** a resposta é `401` com `error.code: unauthenticated`

#### Scenario: Usuário não provisionado
- **WHEN** um token válido de `vertice` traz um `sub` que não existe no Tenant
- **THEN** a resposta é `403 user_not_provisioned`, idêntica à de um `sub` de outro Tenant

### Requirement: Isolamento entre Tenants no consumo
Atende à história 5. Os valores devolvidos SHALL vir do Postgres sob o RLS do Tenant do token, nunca de header ou corpo.

#### Scenario: Ana e Bruno
- **GIVEN** Ana (`vertice`) e Bruno (`acme`) com consumos diferentes
- **WHEN** cada um consulta
- **THEN** cada um recebe só o seu consumo, com o limite do seu Plano e o Teto da sua Equipe, e nada do outro Tenant

#### Scenario: Tenant do token, não de header
- **WHEN** Ana consulta com um header `x-tenant-id: acme`
- **THEN** a resposta traz o consumo de Ana em `vertice`

#### Scenario: Teste genérico de isolamento
- **WHEN** o teste genérico percorre os endpoints autenticados
- **THEN** `GET /v1/usage` está na lista e nunca devolve dado do outro Tenant
