# Design

## Context

O repositório está sem código (`src/`, `tests/`, `db/` e `infra/` vazios). As decisões estão em `docs/decisoes-mva.md` (com o "Corte do prazo" de 12/12), no `GLOSSARY.md` e nos ADR-001 e ADR-002. Esta change entrega a base que as changes 2 a 4 estendem: elas adicionam rota, orçamento e auditoria ao mesmo pipeline, sem reabrir a estrutura. Motivação em `proposal.md`.

Restrições: Gateway sem estado; `Core` sem provedor, EF Core ou Npgsql; custo sempre calculado pelo núcleo; prompts e respostas nunca em log; dados sintéticos; execução e testes só com Docker.

## Goals / Non-Goals

**Goals:**
- Pipeline com os pontos de extensão certos (rota, orçamento, PII, auditoria), cada um um passo plugável que as changes seguintes preenchem.
- Isolamento por RLS provado por teste contra Postgres real.
- Trocar provedor, emissor e catálogo só por configuração, provado por teste.

**Non-Goals:**
- Nenhum passo de rota, orçamento, PII ou auditoria. O pipeline desta change é: autenticação → usuário → streaming → alias e Plano → Provedor → resposta.
- Telemetria (OpenTelemetry) e feature flags (cortadas). Só log estruturado com `request_id`, `tenant_id`, `team_id` e `user_id`.

## Decisions

### 1. Estrutura da solução
`src/Orbita.Gateway.Core` (pipeline, tipos canônicos, portas), `src/Orbita.Gateway.Data` (EF Core, Npgsql, acesso com RLS), `src/Orbita.Providers.Simulated`, `src/Orbita.Gateway.Api` (host, autenticação, borda Anthropic, composição) e `tests/` com `Orbita.Architecture.Tests`, `Orbita.Gateway.UnitTests` e `Orbita.Gateway.IntegrationTests`. O `Orbita.Providers.Anthropic` fica para a change 3. *Alternativa:* um projeto só, mais rápido, mas o teste de arquitetura (ADR-001) perde o sentido.

### 2. Pipeline como sequência de passos
O núcleo expõe um `MessagePipeline` que executa passos em ordem sobre um `RequestContext` (Tenant, Equipe, Usuário, Frente, alias, resultado da rota, `request_id`). Cada passo devolve sucesso ou um `CanonicalError`. As changes 2 a 4 inserem passos entre os existentes. *Alternativa:* middleware do ASP.NET; recusada porque o núcleo não pode depender do host e porque os passos precisam compartilhar a transação (change 3 e 4).

### 3. Erro canônico e borda
`CanonicalError(status, code)` no `Core`. Uma função única `AnthropicErrorWriter` em `Api` monta `{type:"error", error:{type, code, message}, request_id}` e o header `x-orbita-error-code`. O mapa de código para `error.type` vive na borda. Testes comparam `code`.

### 4. Autenticação
`Microsoft.AspNetCore.Authentication.JwtBearer` com `ValidAlgorithms = [RS256]`, validação de `iss`, `aud`, `exp` e `nbf` e `ClockSkew` de 60 s por configuração. Chave pública (PEM) por configuração; `Authority` só se configurada (aí o middleware faz descoberta). Um evento de `OnMessageReceived` lê `Authorization: Bearer` ou, na falta, `x-api-key`. O nome do claim de tenant é configurável (`Auth:TenantClaim`, padrão `tenant_id`). *Alternativa:* validador próprio, proibido pela decisão.

`/dev/token` (só em `Development`): a chave privada vem de `Auth:DevSigning:PrivateKeyPath`, um arquivo num volume do compose (fora do repositório). Se o arquivo não existir, o Gateway gera um par RSA 2048 e o grava ali na primeira subida; a chave pública usada na validação é derivada desse mesmo arquivo. Assim os tokens de dev sobrevivem a reinícios e nenhum segredo vai para o Git. Testes injetam as próprias chaves por configuração. Fora de `Development`, sem `Auth:PublicKeyPem` ou `Authority`, o processo não inicia.

Resolução do Usuário: um passo chama `IUserDirectory` com o `sub`. Ausente → `403 user_not_provisioned`.

### 5. Frente
`Auth:FrontByAzp` (dicionário) em configuração; `Frente` é um `string?` no `TenantContext`. O valor nulo é aceito e fica para as métricas e a auditoria futuras.

### 6. Persistência, RLS e migrations
- **Migrations em SQL versionado, aplicadas pelo Flyway** (imagem oficial, serviço `migrate` do compose) com o papel `orbita_owner`. Arquivos em `db/migrations/V001__roles.sql`, `V002__tenancy.sql` etc. O Flyway dá checksum (migration já aplicada que mude falha), lock contra execuções simultâneas, transação por arquivo e placeholders (a senha do `orbita_app` vem do `.env`). SQL porque papéis, `GRANT`, `FORCE ROW LEVEL SECURITY` e políticas não são modelados pelo EF; com migrations do EF seriam `migrationBuilder.Sql` escondido em C# e com snapshot divergente, e rodariam no Gateway, misturando os papéis do ADR-002. O EF Core só consulta e grava, com entidades mapeadas à mão; os testes de integração contra o Postgres real pegam divergência entre mapeamento e esquema. *Alternativas:* DbUp (mais um projeto .NET, menos recursos) e script `psql` próprio (reimplementaria checksum e lock).
- **Seed separado das migrations:** os dados de Ana, Bruno, `vertice` e `acme` ficam em `db/seed/` (repetível, idempotente), num local do Flyway ativado só no compose de desenvolvimento e de testes. Nenhuma migration versionada carrega dado de demonstração.
- **Papéis:** `orbita_owner` (dono, só migrations) e `orbita_app` (`LOGIN`, com senha por variável de ambiente; sem `BYPASSRLS`). `orbita_app` recebe `SELECT` em `tenants`, `teams`, `plans`, `users`; as demais permissões entram com as changes seguintes.
- **Sessão:** um `TenantScopedDbContextFactory` abre a conexão, inicia a transação do Pedido e executa `SELECT set_config('app.tenant_id', @t, true)` antes de qualquer consulta. Não há outro caminho para obter um `DbContext` no `Api`.
- **Políticas:** em `teams`, `plans`, `users`: `USING (tenant_id = current_setting('app.tenant_id', true))` (o tenant é o slug, `text`, igual ao claim do token); sem tenant definido a expressão vira `NULL` e devolve zero linhas. Em `tenants`: `USING (id = current_setting('app.tenant_id', true))`.
- **Teto e Cota:** `teams.monthly_cap_usd numeric(12,4) NOT NULL CHECK (> 0)`; `plans.monthly_quota_usd` e `plans.allowed_aliases text[]`. Chaves estrangeiras compostas `(tenant_id, id)` garantem que equipe e Plano do usuário são do mesmo Tenant.
- **Sem lookup do `sub` fora do Tenant:** o `sub` é consultado sob o RLS do Tenant do token. Usuário de outro Tenant é "ausente".

### 7. Catálogo
`ICatalogStore` (em `Core`) com implementação por `IOptions<CatalogOptions>` em `Api`. Validação na inicialização cruza os aliases com os `IChatClient` registrados por chave (keyed services) e falha cedo. Preço marcado `"a preencher"` é aceito em `Development` e vira aviso.

### 8. Simulated
`Orbita.Providers.Simulated` registra `IChatClient` por chave `simulated`. Devolve texto determinístico derivado da entrada (por exemplo, eco com prefixo e contagem de palavras) e uso de tokens por um contador fixo (palavras × constante). Opções de teste: erro, atraso, motivo de término alternativo (`length`) e uso em campos alternativos. Isso cobre o teste de provedor de formato diferente (ADR-001, garantia 5).

### 9. Testes
- **Unidade:** erro canônico, mapeamento de motivo de término, custo, validação do catálogo.
- **Arquitetura:** NetArchTest no `Core`.
- **Integração:** `WebApplicationFactory` contra o `postgres` do compose (sem Testcontainers, decisão de entrega). O esquema e o seed vêm do `migrate` uma vez por execução; os testes limpam pelo papel dono. Cobrem RLS (conexão sem tenant, conexão reaproveitada, gravação cruzada), papéis, isolamento genérico, dois emissores e dois catálogos simulados.
- Perfil `tests` do compose roda `dotnet test` contra o `postgres`.

### 10. Compose
`infra/docker-compose.yml` (e atalho na raiz): `postgres`, `migrate` (Flyway; depende de `postgres` saudável; aplica `db/migrations` e, em dev e testes, `db/seed`), `gateway` (depende de `migrate` concluído), perfil `tests`. Senhas por `.env`, com `.env.example` sem valores e `.env` no `.gitignore`.

## Risks / Trade-offs

- [Pipeline por passos pode ser mais abstrato que o necessário] → Só há uma interface (`IPipelineStep`) e a ordem é fixa em código; o ganho é as changes 2 a 4 encaixarem passos sem reescrever.
- [Chave de dev gravada em volume] → Só existe em `Development`, não vai para o repositório (`.gitignore`) e é descartada com `docker compose down -v`; fora de `Development` o processo exige chave pública ou `Authority`.
- [SQL cru nas migrations fora do EF] → É o que expressa papéis e RLS; a verificação é o teste de banco com papel real. [Flyway é uma ferramenta Java fora do ecossistema .NET] → Roda só como imagem no compose; ninguém precisa instalá-la.
- [Sem OpenTelemetry, a observabilidade do MVA é só log] → Logs estruturados com `request_id`, `tenant_id`, `team_id`, `user_id`, nunca conteúdo; o desenho de métricas segue em `docs/decisoes-mva.md` e no documento de arquitetura.
- [Teto e Cota existem como dado mas nada os aplica ainda] → Declarado; a change 3 os usa. Os requisitos da `tenant-directory` só garantem a integridade dos dados.

## Migration Plan

Projeto novo, sem migração de dados. `docker compose up` aplica as migrations (e o seed, em desenvolvimento e testes). Reversão: `docker compose down -v`.

## Open Questions

- **Adaptador Anthropic:** nenhuma change lista explicitamente `Orbita.Providers.Anthropic`. Proposta: entregá-lo na change 3 (`gateway-budget`), junto com a resiliência frente ao provedor, que só faz sentido com um provedor real. Se preferir, antecipe para esta change.
- **Rota automática:** o `model` da API da Anthropic é obrigatório e esta change só aceita um alias. Como o cliente pede "deixe a Órbita escolher" (por exemplo, um alias `orbita-auto`) é decisão da change 2; aqui o pedido com alias explícito já funciona.
- **Valor dos preços:** continuam "a preencher" até a Sabrina confirmar na página oficial, antes da change 3 (sem preço o orçamento nunca bloqueia).
