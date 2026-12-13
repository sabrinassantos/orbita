# tenant-isolation Specification

## Purpose

Garante que um Tenant só enxergue os próprios dados, por `tenant_id` na sessão do banco e Row-Level Security, e que o acesso a dado de outro Tenant seja indistinguível de um recurso inexistente (ADR-002). Atende à história 4 da proposta.

## Requirements

### Requirement: O tenant_id é definido na transação de cada pedido
Atende à história 4. O Gateway SHALL definir o tenant da sessão com escopo de transação no início de cada Pedido que toca o banco, e toda consulta do Pedido SHALL rodar nessa transação. O valor SHALL deixar de existir ao fim da transação.

#### Scenario: Conexão reaproveitada
- **GIVEN** um pedido de `vertice` que terminou e devolveu a conexão ao pool
- **WHEN** a mesma conexão é usada por uma consulta sem tenant definido
- **THEN** a consulta devolve zero linhas, sem enxergar `vertice`

#### Scenario: Conexão sem tenant
- **WHEN** uma consulta roda numa conexão sem tenant definido
- **THEN** ela devolve zero linhas em `teams`, `plans` e `users`

### Requirement: O RLS não pode ser burlado pela aplicação
Atende à história 4. As tabelas com `tenant_id` SHALL ter RLS ativo e forçado. O papel da aplicação SHALL NOT ser dono das tabelas nem superusuário, e as migrations SHALL rodar com outro papel.

#### Scenario: Papel da aplicação
- **WHEN** se inspeciona o papel que o Gateway usa em runtime
- **THEN** ele não é dono de nenhuma tabela, não é superusuário e não tem `BYPASSRLS`

#### Scenario: FORCE ROW LEVEL SECURITY
- **WHEN** se inspeciona `teams`, `plans` e `users`
- **THEN** cada uma tem RLS habilitado e forçado

#### Scenario: Gravação em outro tenant
- **GIVEN** a sessão definida para `vertice`
- **WHEN** se tenta inserir uma linha com `tenant_id` de `acme`
- **THEN** o banco recusa a gravação

### Requirement: A tabela tenants é a exceção e não vaza outros Tenants
Atende à história 4. A tabela `tenants` SHALL ter como chave o próprio tenant e SHALL expor ao papel da aplicação apenas a linha do tenant da sessão.

#### Scenario: Listar tenants
- **GIVEN** a sessão definida para `acme`
- **WHEN** se consulta `tenants`
- **THEN** só a linha de `acme` é devolvida

### Requirement: Cada endpoint que lê dados de Tenant tem teste de isolamento
Atende à história 4. A suíte SHALL ter um teste genérico que percorre os endpoints autenticados com dois Tenants semeados e confere que o usuário de um nunca recebe dado do outro.

#### Scenario: GET /v1/models
- **GIVEN** Ana (`vertice`) e Bruno (`acme`) com Planos diferentes
- **WHEN** cada um lista os modelos
- **THEN** cada um recebe só os aliases do seu Plano, e nada do outro Tenant

#### Scenario: POST /v1/messages
- **WHEN** Ana e Bruno enviam pedidos
- **THEN** o contexto de cada pedido usa só o Tenant, a Equipe e o Plano do próprio token

### Requirement: Migrations versionadas desde a primeira tabela
Atende às histórias 4 e 5. O esquema, as políticas de RLS e os papéis SHALL ser criados por migrations versionadas e reaplicáveis, rodando com o papel dono, num passo separado do Gateway.

#### Scenario: Banco novo
- **WHEN** o passo de migração roda contra um Postgres vazio
- **THEN** o esquema, os papéis, as políticas e o seed ficam aplicados e o Gateway sobe com o papel da aplicação

#### Scenario: Migração repetida
- **WHEN** o passo de migração roda de novo
- **THEN** nenhuma migração já aplicada é executada outra vez e nada falha
