# Proposal

## Why

O Gateway é o produto central da Órbita e nada do resto (rota, orçamento, auditoria, protótipos) existe sem a base: um `/v1/messages` autenticado, que sabe de qual **Tenant**, **Equipe** e **Plano** vem cada **Pedido**, que isola os dados por Tenant no banco e que fala com um **Provedor** atrás de um **Alias de modelo**. Esta é a change 1 de 8 e é o alicerce das demais. O prazo é de 1 semana (entrega em 14/12, 10h), então o corte de `docs/decisoes-mva.md` ("Corte do prazo") vale: só o que o desafio exige.

## What Changes

- Solução .NET com cinco projetos (`Orbita.Gateway.Core`, `Orbita.Gateway.Data`, `Orbita.Providers.Simulated`, `Orbita.Gateway.Api`, e os testes), com o teste de arquitetura que impede o `Core` de referenciar pacote de provedor, EF Core ou Npgsql. O projeto `Orbita.Providers.Anthropic` **não** entra aqui (ver "Fora de escopo").
- `POST /v1/messages` no formato da API da Anthropic, **sem streaming** (`stream: true` devolve `400 streaming_not_supported`), com o pipeline mínimo: autenticação, resolução do usuário, validação do alias e do Plano, chamada ao Provedor, resposta com `request_id`.
- `GET /v1/models`, listando só os **Aliases de modelo** permitidos pelo **Plano** do usuário.
- Autenticação por JWT RS256 validado por `Authority`/`Audience` (ou chave pública) configuráveis, token por `Authorization: Bearer` e `x-api-key`, `tenant_id` sempre do token, `sub` opaco como identidade do **Usuário**, `403 user_not_provisioned`, e a **Frente** derivada do `azp` por uma tabela em configuração. Emissor de teste `/dev/token`, só em desenvolvimento.
- Estrutura multi-tenant no Postgres: `tenants`, `teams` (com **Teto da equipe** obrigatório), `plans` (com **Cota** e Aliases permitidos), `users`, com seed de `vertice` e `acme`, Ana e Bruno. Costura `IUserDirectory`.
- Isolamento por RLS (ADR-002): `tenant_id` por `set_config(..., true)` na transação do pedido, papéis separados (dono das migrations e papel da aplicação), `FORCE ROW LEVEL SECURITY`, migrations versionadas.
- **Catálogo** em configuração (`ICatalogStore`), global, com preço e `MaxInputTokens` por alias.
- Adaptador **Simulated** determinístico (e um modo que finge um provedor de vocabulário diferente, ADR-001).
- Erro canônico no núcleo, traduzido na borda para o formato Anthropic (`error.code`, `request_id`, `x-orbita-error-code`).
- `/health/live` e `/health/ready`, configuração por variáveis de ambiente (12-factor), `docker compose up` com `postgres`, `migrate` e `gateway`, e perfil `tests`.
- Teste de isolamento entre Tenants (API e banco) para cada endpoint que lê dados de Tenant.

## Decisões de `docs/decisoes-mva.md` que a change implementa

- Stack e infraestrutura (todas, exceto a chave da Anthropic, que só é usada pelo adaptador real).
- Identidade: JWT por OIDC configurável, claims, `azp` → Frente, `x-api-key`, teste de troca de emissor, usuário pelo `sub`, tabela de usuários, `IUserDirectory`, `403 user_not_provisioned`.
- Endpoints e erros: `/v1/messages`, `/v1/models`, `400 unknown_model`, `400 streaming_not_supported`, `403 alias_not_allowed`, erro canônico e tradução na borda, independência de provedor.
- Modelos e catálogo (aliases, Simulated, catálogo em configuração, preço "a preencher").
- Isolamento entre tenants (RLS e regras do ADR-002).
- Preparação para escalar: Gateway sem estado, costuras `ICatalogStore` e `IUserDirectory`, 12-factor, health.
- Plano, cota e orçamento: **apenas a estrutura** (Teto obrigatório na Equipe, Cota e Aliases no Plano, seed).

## Fora de escopo e por quê

| Item | Por quê |
|---|---|
| OpenTelemetry, métricas por Frente, métrica de retries, Aspire Dashboard | Cortados em 12/12 ("Corte do prazo"); ficam como desenho no documento de arquitetura. A Frente já é gravada no contexto do pedido para a auditoria. |
| Feature flags (`IFeatureFlags`) | Cortadas em 12/12. |
| Descoberta OIDC e JWKS do emissor de dev | Cortados em 12/12: o `/dev/token` assina um JWT RS256 e o Gateway valida por chave configurada. |
| Streaming | Cortado em 12/12; `stream: true` é recusado com `400`. |
| Teste de contrato com o SDK oficial | Cortado em 12/12; a CLI Dev (change 7) exercita o caminho. |
| Rota automática, estimador de tokens, `context_too_large` | Change 2 (`gateway-routing`). |
| Reserva, Liquidação, aviso e bloqueio de orçamento, `GET /v1/usage`, resiliência frente ao provedor, adaptador Anthropic | Change 3 (`gateway-budget`). Aqui o Teto e a Cota só existem como dado. |
| Linha de auditoria e mascaramento de PII e segredos | Change 4 (`gateway-audit-pii`). Esta change não grava auditoria nem altera o conteúdo do pedido. Só existe aqui a recusa simples de corpo inválido e de bloco que não seja texto (`400 invalid_request` e `400 unsupported_content`), para nunca descartar conteúdo em silêncio. |
| API de administração, claim `role`, consulta da auditoria | Change 5 (`gateway-admin`, cortada). O seed atende. |

## Histórias de usuário

1. **Como membro, quero enviar um pedido a `/v1/messages` com um Alias de modelo, para receber a resposta do modelo pelo Gateway.**
   - Dado um token válido de usuário provisionado e um alias permitido pelo seu Plano, o pedido devolve `200` no formato Anthropic com `request_id`.
   - Alias inexistente devolve `400 unknown_model`; alias fora do Plano devolve `403 alias_not_allowed`; `stream: true` devolve `400 streaming_not_supported`. Nenhum desses chama o Provedor.
   - Todo erro traz `request_id`, `error.code` e `x-orbita-error-code`.
2. **Como membro, quero listar os modelos que posso usar, para escolher um alias sem tentar e errar.**
   - `GET /v1/models` devolve só os aliases do meu Plano, no formato Anthropic.
3. **Como desenvolvedor de uma Aplicação cliente, quero autenticar com um JWT e ser identificado como Office, Dev ou sem Frente, para que o Gateway saiba quem chama sem confiar em header.**
   - Token inválido (assinatura, `iss`, `aud`, `exp`, `nbf`, algoritmo) devolve `401`.
   - `tenant_id` vem só do token. Token com `sub` desconhecido devolve `403 user_not_provisioned`.
   - `azp` mapeado vira Frente; `azp` fora da tabela é aceito com Frente nula.
   - A mesma suíte passa com dois emissores de teste de `iss` e `aud` diferentes, só mudando a configuração.
4. **Como operação da Órbita, quero que cada Tenant enxergue apenas os próprios dados, para que um vazamento entre empresas seja impossível mesmo com um erro no código.**
   - Conexão sem `tenant_id` vê zero linhas; conexão reaproveitada não vê o Tenant anterior.
   - O papel da aplicação não é dono das tabelas; `FORCE ROW LEVEL SECURITY` está ativo em todas, menos em `tenants`, que tem política própria.
   - Usuário de `acme` nunca recebe dado de `vertice` em nenhum endpoint; o `sub` de outro Tenant recebe a mesma resposta que um `sub` inexistente (o `404` por identificador entra com o primeiro endpoint de consulta por identificador).
5. **Como operação da Órbita, quero Tenants, Equipes com Teto, Planos e Usuários com seed, para demonstrar o orçamento por equipe nas próximas changes.**
   - Seed com `vertice` e `acme`, Ana (Plano básico) e Bruno (Plano premium) em Tenants diferentes.
   - Criar Equipe sem Teto é recusado pelo banco.
6. **Como desenvolvedor, quero trocar o Provedor de um Alias por configuração e saber que o núcleo não depende de nenhum Provedor, para que a independência seja comprovada por teste.**
   - O teste de arquitetura falha se o `Core` referenciar provedor, EF Core ou Npgsql.
   - A suíte de integração roda com dois catálogos simulados (`simulado-como-anthropic`, `simulado-como-openai`) com as mesmas decisões.
   - O Simulated com vocabulário diferente (`length` em vez de `max_tokens`) chega ao cliente como `stop_reason` correto.
7. **Como operação da Órbita, quero `/health/live` e `/health/ready`, para saber se o Gateway e o banco estão de pé.**
   - `live` devolve `200` sem tocar o banco; `ready` devolve `503` se o Postgres estiver indisponível.

## Capabilities

### New Capabilities
- `gateway-messages`: pipeline de `POST /v1/messages` sem streaming, alias e Plano, adaptador Simulated, erro canônico e tradução na borda.
- `gateway-auth`: validação do JWT, tenant e usuário pelo token, `azp` → Frente, `/dev/token`, `403 user_not_provisioned`.
- `tenant-directory`: Tenants, Equipes com Teto obrigatório, Planos, Usuários, seed e `IUserDirectory`.
- `tenant-isolation`: `tenant_id` na sessão, RLS, papéis, migrations e teste genérico de isolamento.
- `model-catalog`: Catálogo global em configuração, `ICatalogStore` e `GET /v1/models` filtrado pelo Plano.
- `gateway-health`: `/health/live` e `/health/ready` e configuração por ambiente.

### Modified Capabilities
Nenhuma. `openspec/specs/` está vazio.

## Impact

- **Código novo:** `src/Orbita.Gateway.Core`, `src/Orbita.Gateway.Data`, `src/Orbita.Providers.Simulated`, `src/Orbita.Gateway.Api`, `tests/`, `db/` (migrations e seed), `infra/` (Docker Compose), `.env.example`, `.gitignore`.
- **Dependências:** Microsoft.Extensions.AI.Abstractions, ASP.NET Core JWT Bearer, EF Core com Npgsql (só em `Data`), xUnit, NetArchTest.
- **Sistemas:** Postgres (papéis `orbita_owner` e `orbita_app`).
- **Documentação:** a seção "Comandos" do `AGENTS.md` e o `AI-LOG.md` são atualizados ao fim.
- **Pontos em aberto para a revisão:** ver "Questões em aberto" em `design.md` (em especial, qual change entrega o adaptador Anthropic e como o cliente pede rota automática).
