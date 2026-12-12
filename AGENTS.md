# AGENTS.md

Órbita: plataforma de IA com três Frentes (Gateway, Office, Dev). Este repositório é a resposta ao desafio Tech Lead DBuilder, com prazo de 1 semana. Desenvolvimento orientado por spec (OpenSpec).

## Leia antes de trabalhar

1. `docs/decisoes-mva.md`: decisões fechadas (stack, rota, orçamento, PII, auditoria, evals, protótipos). Fonte de verdade para o MVA.
2. `GLOSSARY.md`: vocabulário. Use esses termos e evite os listados em `_Avoid_` (por exemplo, "Tenant" no lugar de "cliente").
3. `docs/adr/`: ADR-001 (provedor agnóstico), ADR-002 (isolamento multi-tenant), ADR-003 (agentes publicáveis), ADR-004 (auditoria imutável).
4. `openspec/specs/` e `openspec/changes/`: o comportamento especificado.

Se uma decisão não estiver nesses arquivos, pergunte à Sabrina. Não invente regra de negócio.

## Fluxo de trabalho

- Uma change do OpenSpec por vez, na ordem de `docs/decisoes-mva.md`: `/opsx:propose`, revisão, `/opsx:apply`, `/opsx:archive`.
- Se o código revelar um erro na spec, corrija a spec (`/opsx:update`) antes de seguir. Spec e código não podem divergir.
- Ao fim de cada change, atualize o `AI-LOG.md`: o que foi pedido, o que a IA gerou e o que foi corrigido, inclusive erros da IA.
- Se uma decisão mudar, atualize `docs/decisoes-mva.md` primeiro, depois as specs.

## Estrutura

| Pasta | Conteúdo |
|---|---|
| `src/` | Gateway (.NET): `Orbita.Gateway.Core` e `Orbita.Providers.*` |
| `agents/` | CLI Dev |
| `web/office/` | Protótipo Office (HTML e JS estático) |
| `db/` | Migrations do Postgres |
| `evals/` | Casos e rubrica dos evals com juiz LLM |
| `tests/` | Testes unitários, de integração e de arquitetura |
| `infra/` | Docker Compose e Keycloak |
| `docs/` | Arquitetura, roadmap, fluxos, ADRs, resultados |

## Regras de código

- Código, nomes e identificadores em inglês. Specs, docs, commits e mensagens ao usuário em pt-BR.
- `Orbita.Gateway.Core` nunca referencia pacote de provedor (Anthropic, OpenAI) nem EF Core ou Npgsql; o acesso ao Postgres fica em `Orbita.Gateway.Data`. Há teste de arquitetura para isso.
- Gateway sem estado: nada de contador ou cache em memória entre pedidos.
- Toda tabela tem `tenant_id` e RLS (a exceção é a própria tabela `tenants`). Toda consulta roda com o tenant definido na sessão, dentro da transação do pedido (ADR-002).
- Todo endpoint novo que lê dados de tenant tem teste de isolamento entre tenants.
- Toda Equipe tem Teto da equipe obrigatório (o desafio exige orçamento por equipe); a Cota do Plano é uma camada extra por Usuário. Não crie equipe sem teto.
- O conteúdo de prompts e respostas nunca é gravado na auditoria nem em logs.
- O custo é sempre calculado pelo núcleo com os preços do catálogo, nunca pelo adaptador.
- Comportamento determinístico é coberto por testes automatizados com o adaptador Simulated. Evals medem qualidade e rodam sob demanda.

## Segurança

- Nunca coloque chave de API no repositório, em logs ou em docs. A chave da Anthropic vem de variável de ambiente ou `dotnet user-secrets`.
- Antes de commitar, confira que `.env` e `secrets.json` não estão no diff.
- Não grave dados pessoais reais em fixtures. Use CPFs sintéticos com formato válido e dígitos verificadores válidos, gerados para teste, e e-mails de domínios de exemplo (`example.com`).

## Comandos

Ainda não existem. Registre aqui o build, o teste, o `docker compose up` e a execução dos evals assim que a primeira change os criar.
