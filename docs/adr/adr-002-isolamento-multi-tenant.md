# ADR-002: Isolamento multi-tenant por `tenant_id` e RLS no Postgres

- **Status:** Aceito para o MVA (revisão externa pendente)
- **Data:** 2026-12-12
- **Decisores:** Sabrina (Tech Lead)
- **Relacionados:** ADR-001 (Gateway agnóstico de provedor), ADR-004 (Auditoria imutável)

Os **Tenants** compartilham um Postgres e um Gateway sem estado. Toda tabela tem `tenant_id`, e o Row-Level Security garante que uma consulta só enxergue as linhas do tenant do JWT. O isolamento é testado de ponta a ponta (API e banco).

## Considered Options

- **Banco ou schema por tenant:** isolamento físico mais forte, mas migrações e operação multiplicam por tenant. Fica como reforço quando um cliente exigir isolamento físico.
- **Filtro só no código da aplicação:** um `WHERE` esquecido vaza dados. O RLS é a segunda barreira.

## Consequences

- O catálogo de **Aliases de modelo** é global; só a política de quais aliases cada tenant usa é por tenant.
- O Gateway define `tenant_id` na sessão do banco a cada pedido. Esquecer isso resulta em zero linhas, nunca em linhas de outro tenant.

## Regras para o RLS não ser burlado

1. O `tenant_id` é definido com `set_config('app.tenant_id', ..., true)` **dentro da transação** de cada pedido. Definido fora da transação, o valor sobrevive na conexão do pool e vaza para o pedido seguinte.
2. O papel da aplicação não é dono das tabelas nem superusuário. O dono ignora o RLS e pode desfazer `REVOKE`; as migrations rodam com um papel separado.
3. Todas as tabelas usam `FORCE ROW LEVEL SECURITY`.
4. Teste de banco: uma conexão sem `tenant_id` definido devolve zero linhas, e uma conexão reaproveitada não enxerga o tenant do pedido anterior.

Sem essas regras o RLS falha em silêncio.
