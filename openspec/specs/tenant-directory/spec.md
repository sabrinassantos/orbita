# tenant-directory Specification

## Purpose

Define a estrutura de Tenants, Equipes com Teto obrigatório, Planos e Usuários no Postgres, o seed do MVA e a costura que resolve um Usuário pelo `sub`. Os valores de Cota e Teto são só dados nesta change; quem os aplica é a `gateway-budget`. Atende à história 5 da proposta.

## Requirements

### Requirement: Estrutura de Tenants, Equipes, Planos e Usuários
Atende à história 5. O banco SHALL ter `tenants`, `teams`, `plans` e `users`. Toda tabela, exceto `tenants`, SHALL ter `tenant_id`. Um Usuário SHALL pertencer a exatamente uma Equipe e ter exatamente um Plano, ambos do mesmo Tenant.

#### Scenario: Usuário com equipe e plano de outro tenant
- **WHEN** se tenta inserir um usuário de `vertice` com a equipe ou o Plano de `acme`
- **THEN** o banco recusa a linha

#### Scenario: Usuário sem equipe
- **WHEN** se tenta inserir um usuário sem `team_id` ou sem `plan_id`
- **THEN** o banco recusa a linha

### Requirement: Toda Equipe tem Teto da equipe obrigatório
Atende à história 5. O banco SHALL recusar uma Equipe sem Teto da equipe ou com Teto menor ou igual a zero. O Teto SHALL ser um valor mensal em USD.

#### Scenario: Equipe sem teto
- **WHEN** se tenta inserir uma Equipe com Teto nulo
- **THEN** o banco recusa a linha

#### Scenario: Equipe com teto zero ou negativo
- **WHEN** se tenta inserir uma Equipe com Teto `0` ou negativo
- **THEN** o banco recusa a linha

### Requirement: O Plano define Cota e Aliases permitidos
Atende à história 5. O Plano SHALL guardar a Cota mensal em USD e a lista de Aliases de modelo permitidos, por Tenant. O Plano básico SHALL permitir só `orbita-economico`, e o premium SHALL permitir `orbita-economico` e `orbita-premium`.

#### Scenario: Aliases do Plano básico
- **WHEN** se consulta o Plano básico de `vertice`
- **THEN** ele lista apenas `orbita-economico` e tem Cota maior que zero

### Requirement: Seed do MVA
Atende à história 5. O seed SHALL criar os Tenants `vertice` e `acme`, ao menos uma Equipe com Teto em cada um, os Planos básico e premium em cada um, e os Usuários Ana (Plano básico, `vertice`) e Bruno (Plano premium, `acme`) com `sub` fixo, opaco e em formato UUID. O seed SHALL ser idempotente e usar só dados sintéticos, com domínio `example.com`.

#### Scenario: Seed aplicado duas vezes
- **WHEN** o seed roda duas vezes
- **THEN** o banco tem os mesmos Tenants, Equipes, Planos e Usuários, sem duplicados

#### Scenario: Ana e Bruno em Tenants diferentes
- **WHEN** se consulta o seed
- **THEN** Ana pertence a `vertice` com Plano básico e Bruno pertence a `acme` com Plano premium

### Requirement: IUserDirectory resolve o Usuário pelo sub
Atende às histórias 3 e 5. A costura `IUserDirectory` SHALL devolver, dado o `sub` e o Tenant do contexto, o Usuário, a Equipe (com o Teto) e o Plano, ou ausência se o `sub` não existir naquele Tenant.

#### Scenario: Usuário existente
- **WHEN** se resolve o `sub` de Ana no Tenant `vertice`
- **THEN** o resultado traz a Equipe, o Teto da equipe, o Plano e os Aliases permitidos

#### Scenario: Usuário de outro Tenant
- **WHEN** se resolve o `sub` de Bruno no Tenant `vertice`
- **THEN** o resultado é ausência, idêntico a um `sub` que não existe
