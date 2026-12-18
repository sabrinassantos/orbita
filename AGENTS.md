# AGENTS.md

Órbita: plataforma de IA com três Frentes (Gateway, Office, Dev). Este repositório é a resposta ao desafio Tech Lead DBuilder, com prazo de 1 semana. Desenvolvimento orientado por spec (OpenSpec).

## Leia antes de trabalhar

1. `docs/decisoes-mva.md`: decisões fechadas (stack, rota, orçamento, PII, auditoria, evals, protótipos). Fonte de verdade para o MVA.
2. `GLOSSARY.md`: vocabulário. Use esses termos e evite os listados em `_Avoid_` (por exemplo, "Tenant" no lugar de "cliente").
3. `docs/adr/`: ADR-001 (provedor agnóstico), ADR-002 (isolamento multi-tenant), ADR-003 (agentes publicáveis), ADR-004 (auditoria imutável).
4. `openspec/specs/` e `openspec/changes/`: o comportamento especificado.

Se uma decisão não estiver nesses arquivos, pergunte à Sabrina. Não invente regra de negócio.

## Fluxo de trabalho

- Uma change do OpenSpec por vez, na ordem de `docs/decisoes-mva.md`: `/openspec-propose`, revisão, `/openspec-apply-change`, `/openspec-archive-change`.
- Se o código revelar um erro na spec, corrija a spec (`/openspec-update-change`) antes de seguir. Spec e código não podem divergir.
- Ao fim de cada change, atualize o `AI-LOG.md`: o que foi pedido, o que a IA gerou e o que foi corrigido, inclusive erros da IA.
- Se uma decisão mudar, atualize `docs/decisoes-mva.md` primeiro, depois as specs.

## Estrutura

| Pasta | Conteúdo |
|---|---|
| `src/` | Gateway (.NET): `Orbita.Gateway.Core` e `Orbita.Providers.*` |
| `agents/` | CLI Dev (`Orbita.Dev.Cli`, executável `orbita`) e o Agente de revisão em `agents/definitions/` |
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
- Cada teste vai para o projeto certo, em `tests/`:
  - `Orbita.Gateway.UnitTests`: uma classe ou função isolada, sem banco, sem host HTTP e sem I/O. Pode referenciar `Core`, `Api` e o Simulated. Se o teste não precisa de Postgres nem de `GatewayFactory`, ele é unitário, mesmo que a classe testada fique na `Api` (por exemplo, mapeador e adaptador de flags).
  - `Orbita.Gateway.IntegrationTests`: sobe o Gateway (`GatewayFactory`) ou usa o Postgres, e valida a colaboração real entre as peças (RLS, pipeline completo, autenticação, inicialização).
  - `Orbita.Architecture.Tests`: regras de dependência entre projetos.
  - Não mova um teste para a integração só porque o projeto de testes unitários não referencia o que ele precisa: adicione a referência. Ao criar um teste, confira antes se ele usa `GatewayFactory` ou `TestDb`; se não usa, o lugar é o projeto de testes unitários. Classes da `Api` podem ser testadas sem host; `Program` e os endpoints, não.

## Segurança

- Nunca coloque chave de API no repositório, em logs ou em docs. A chave da Anthropic vem de variável de ambiente ou `dotnet user-secrets`.
- Antes de commitar, confira que `.env` e `secrets.json` não estão no diff.
- Não grave dados pessoais reais em fixtures. Use CPFs sintéticos com formato válido e dígitos verificadores válidos, gerados para teste, e e-mails de domínios de exemplo (`example.com`).

## Comandos

O `.env` é opcional: sem ele, o compose usa senhas de desenvolvimento (só em `127.0.0.1`) e o adaptador Simulated, então `docker compose up --build` funciona de um clone limpo. Copie `.env.example` para `.env` só para trocar senhas, portas ou ligar a Anthropic (o `.env` nunca vai para o Git). Para o Gateway e os testes só é preciso Docker.

- Subir tudo (Postgres, migrations com seed e Gateway em `http://127.0.0.1:8080`): `docker compose up --build`
- Painel de observabilidade (Aspire Dashboard, anônimo, só em `127.0.0.1`): `http://127.0.0.1:18888` (mude com `DASHBOARD_PORT` no `.env`). Mostra métricas de custo, tokens e latência por Tenant, Equipe e Frente, traces e logs do Gateway. Em memória: reiniciar apaga. Sem `OTEL_EXPORTER_OTLP_ENDPOINT`, o Gateway não exporta nada.
- Página do Office (Gateway no ar, sem chave): `http://127.0.0.1:8080/office/`. A fonte é `web/office/`; o projeto `Orbita.Gateway.Api` a copia para `office/` na saída e a serve em `/office/`. Depois de mudar a página, rode `docker compose up -d --build gateway`.
- Token de teste (só em Development): `POST /dev/token` com `{"sub","tenant_id","client_id"}`. Usuários do seed: Ana (`a0000000-0000-4000-8000-000000000001`, tenant `vertice`, Plano básico) e Bruno (`b0000000-0000-4000-8000-000000000002`, tenant `acme`, Plano premium).
- Todos os testes, só com Docker: `docker compose --profile tests run --rm --build tests`
- Testes fora do Docker: `docker compose up -d postgres migrate`, depois `dotnet test Orbita.sln` (o Postgres do compose escuta em `127.0.0.1:5433`)
- Build: `dotnet build Orbita.sln`
- Análise estática (SonarQube, perfil opcional): `docker compose --profile sonar up -d sonarqube` (UI em `http://127.0.0.1:9100`, login inicial `admin`/`admin`), depois `docker compose --profile sonar run --rm --build sonar-scan` (sem `SONAR_TOKEN`, o scan gera o token com o login `admin`/`admin`; se você trocou a senha, defina `SONAR_TOKEN` no `.env`). A Community não analisa PR, só a branch principal.
- Migrations: SQL versionado em `db/migrations` (Flyway, serviço `migrate`); o seed fica em `db/seed` e só roda em desenvolvimento e testes. Mudar uma migration já aplicada falha por checksum: crie uma nova versão.
- CLI Dev (só com Docker, sem chave): `docker compose --profile dev-cli run --rm --build dev-cli review --diff HEAD~1 --context <arquivo>` e `docker compose --profile dev-cli run --rm dev-cli usage`. A revisão vai para a saída padrão, o resto para a de erro; saída 0 ok, 1 entrada inválida, 2 o Gateway recusou, 3 configuração ou conexão. Fora do Docker: `dotnet run --project agents/Orbita.Dev.Cli -- review --diff HEAD~1`. A CLI não referencia `Core`, `Data` nem `Api` (teste de arquitetura).
- Evals: sem chave rodam no Simulated por padrão (`EVALS_ALLOW_SIMULATED=true` no compose; o relatório sai marcado como simulado e as notas não medem qualidade). Real (sob demanda, custa dinheiro): siga o bloco MODO REAL do `.env.example`, com `EVALS_ALLOW_SIMULATED=false`, `ANTHROPIC_API_KEY`, `ORBITA_ECONOMICO_PROVIDER=anthropic`, `ORBITA_PREMIUM_PROVIDER=anthropic` e os preços reais no `.env`, suba o Gateway (`docker compose up -d --build`) e rode `docker compose --profile evals run --rm --build evals`. Passam pelo Gateway na equipe `Evals` (Teto de 10 USD, Usuário `Evals`). O relatório sai em `docs/resultados/evals-AAAA-MM-DD.md`; código de saída 0 aprova, 1 reprova (gate global ou piso por caso), 2 interrompe por orçamento e 3 é configuração inválida. `EVALS_RUNS` muda as execuções por caso (padrão 3). `EVALS_TENANT` e `EVALS_USER_SUB` trocam o Tenant e o Usuário do runner (padrão: `vertice` e o Usuário `Evals` do seed); só os testes automatizados as usam, com um Tenant temporário, porque o gasto da equipe `Evals` persiste no banco. Sem `temperature` (os modelos Claude 5 recusam): o juiz não é determinístico.
