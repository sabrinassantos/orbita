# architecture-rules Specification

## Purpose

Define as regras de estrutura do repositório que o build verifica sozinho, para que as regras de código do `AGENTS.md` não dependam de revisão manual. A regra de dependência do Core (sem provedor, EF Core, Npgsql) já é verificada e fica fora desta spec. Atende à história 4 da proposta.

## ADDED Requirements

### Requirement: O Gateway não guarda estado em memória entre pedidos
Atende à história 4. Os tipos de `Orbita.Gateway.Core`, `Orbita.Gateway.Data` e `Orbita.Gateway.Api` SHALL NOT declarar campo estático mutável (exceto os instrumentos de telemetria, `Meter` e `ActivitySource`, e os de leitura apenas, `readonly`), nem coleção concorrente, nem `MemoryCache`.

#### Scenario: Campo estático mutável
- **WHEN** um tipo declara `static int _count` ou `static Dictionary<,>` não `readonly`
- **THEN** o teste de arquitetura falha e nomeia o tipo

#### Scenario: Estado legítimo
- **WHEN** um tipo declara `static readonly Regex` ou o `Meter` da telemetria
- **THEN** o teste passa

### Requirement: Adaptadores de provedor não dependem um do outro
Atende à história 4. `Orbita.Providers.Anthropic` e `Orbita.Providers.Simulated` SHALL depender só do `Core` (e de pacotes), nunca um do outro, de `Data` ou de `Api`.

#### Scenario: Dependência cruzada
- **WHEN** o Simulated referencia um tipo do adaptador Anthropic
- **THEN** o teste de arquitetura falha

### Requirement: Nada de `src/` depende dos evals
Atende à história 4. Nenhum projeto de `src/` SHALL referenciar o projeto `Orbita.Evals`; e o `Orbita.Evals` SHALL NOT referenciar `Core`, `Data`, `Api` nem os adaptadores.

#### Scenario: Referência indevida
- **WHEN** `Orbita.Gateway.Api.csproj` referencia `Orbita.Evals` ou o `Orbita.Evals` referencia `Orbita.Gateway.Core`
- **THEN** o teste falha

### Requirement: Toda tabela tem `tenant_id` e RLS forçado
Atende à história 4. Todas as tabelas do esquema público, exceto `tenants` e a tabela de histórico do Flyway, SHALL ter a coluna `tenant_id`, RLS habilitado e **forçado** (`FORCE ROW LEVEL SECURITY`) e ao menos uma política. A verificação roda contra o Postgres real.

#### Scenario: Tabela nova sem RLS
- **WHEN** uma migration cria uma tabela com `tenant_id` sem habilitar e forçar RLS
- **THEN** o teste falha e nomeia a tabela

#### Scenario: Exceções
- **WHEN** o teste lista as tabelas
- **THEN** só `tenants` e `flyway_schema_history` ficam de fora
