# Proposal

## Why

O desafio pede, na Parte 2, um **protótipo mínimo que funcione** para a Frente Dev, **sobre o Gateway construído**. O fluxo já está desenhado em `docs/flows/fluxo-dev.html` (revisar um diff pela linha de comando), mas `agents/` está vazio. Sem o protótipo, a Frente Dev não prova nada: nem que o SDK oficial da Anthropic funciona apontado para o Gateway por um cliente real, nem que o conceito de **Agente** do ADR-003 se sustenta, nem que o medidor de consumo (`GET /v1/usage`) serve a quem desenvolve. Esta change (7 de 8) entrega a **CLI `orbita`**, em versão mínima.

## What Changes

- **Novo projeto `agents/Orbita.Dev.Cli`** (console .NET, executável `orbita`), com o pacote `Anthropic` `13.20.0` (o mesmo do adaptador, do teste de contrato e dos evals) apontado para o Gateway, **sem streaming**. Sem referência a `Core`, `Api` nem `Data`: fala com o Gateway só por HTTP, como uma **Aplicação cliente** de verdade.
- **`orbita review --diff <ref> [--context <arquivo>]...`:** lê o diff do repositório (`git diff <ref>`), anexa os arquivos de `--context` como texto, envia ao Gateway com as instruções do **Agente de revisão** e imprime a revisão. Recusa arquivo binário e inexistente antes de chamar o Gateway. Depois da revisão, mostra o **medidor de consumo** (Cota e Teto da equipe).
- **`orbita usage`:** mostra o consumo do mês (Cota e Teto da equipe) lido de `GET /v1/usage`.
- **Agente definido por um arquivo simples** (`agents/definitions/code-review.md`: instruções e Alias de modelo), sem registro, catálogo nem governança. É o conceito do ADR-003 no menor tamanho possível.
- **Identidade de desenvolvimento:** a CLI pede o token em `POST /dev/token` como `orbita-dev` (o `azp` que o Gateway mapeia para a **Frente** Dev), para o Usuário de teste escolhido (Ana ou Bruno). `ORBITA_TOKEN` aceita um token já emitido (é o caminho para o Keycloak, na Fase 1).
- **Compose:** perfil `dev-cli` (`docker compose --profile dev-cli run --rm dev-cli review ...`), que roda contra o Gateway do compose e o adaptador Simulated, **sem chave**.
- **Erros legíveis:** os códigos canônicos do Gateway (`budget_exceeded`, `rate_limited`, `context_too_large`, `alias_not_allowed`, `user_not_provisioned`, 5xx) viram mensagem em pt-BR com o `request_id`, e a CLI sai com código diferente de 0.
- **Regras de arquitetura:** a CLI não referencia `Core`, `Data`, `Api` nem os adaptadores, e nada de `src/` referencia a CLI (estende a regra que já vale para `evals/`).
- **Documentação:** `AGENTS.md` (seção Comandos), `README.md` (a demonstração da Frente Dev), `docs/decisoes-mva.md` e `AI-LOG.md`.

## Decisões de `docs/decisoes-mva.md` que a change implementa

- "Protótipos, Dev": CLI em .NET com o SDK oficial apontado para o Gateway; fluxo `orbita review --diff HEAD~1 --context src/...`; `--context <arquivo>` repetível como texto, recusa de binários; medidor de consumo ao fim de cada resposta e no comando `orbita usage`; agente definido por um arquivo simples (instruções e alias), conforme o ADR-003; protótipo em `agents/`.
- "Identidade": a Frente vem do `azp` (`orbita-dev` → Dev); o emissor de dev recebe o `client_id`; o `sub` é opaco e estável (UUIDs fixos de Ana e Bruno).
- "Corte do prazo": CLI Dev sem streaming; perfil `dev-cli` do compose; tudo roda só com Docker, sem chave (Simulated).
- ADR-003: nenhuma Frente chama um Provedor diretamente; toda chamada de modelo passa pelo Gateway.

**Decisões novas (registrar em `docs/decisoes-mva.md` ao aplicar):**

| Decisão | Por quê |
|---|---|
| O agente de revisão pede `orbita-auto`, não um alias fixo | Ana tem Plano básico: `orbita-premium` explícito daria `403 alias_not_allowed`. Com `orbita-auto`, um diff grande vai ao premium para quem pode e cai no econômico (com aviso) para quem não pode. A demonstração funciona com os dois Usuários. |
| A CLI **não** estima nem conhece o `MaxInputTokens` | O limite é do Catálogo, no Gateway, e não é exposto; reimplementar o estimador na CLI duplicaria a regra do núcleo ("estimador único"). A CLI mostra o tamanho do contexto (caracteres) e repassa a recusa `context_too_large` do Gateway. Isso ajusta a frase "informa o limite `MaxInputTokens`" do texto anterior. |
| Usuário de teste por `--user ana\|bruno` (padrão `ana`) | Mostra o isolamento e o Plano diferente na demonstração sem token manual. Os `sub` são os UUIDs do seed, em uma tabela mínima da CLI (só desenvolvimento). |
| Códigos de saída: 0 ok, 1 uso ou entrada inválida, 2 o Gateway recusou, 3 configuração ou conexão | Script e CI distinguem "arrume o comando" de "estourou o orçamento". |

## Capabilities

### New Capabilities
- `dev-cli-access`: como a CLI acha o Gateway, obtém identidade (Usuário de teste ou `ORBITA_TOKEN`), aparece como Frente Dev e traduz as recusas do Gateway em mensagens e códigos de saída.
- `dev-cli-review`: o comando `orbita review`, o Agente de revisão definido por arquivo, o contexto de arquivos de texto e o fluxo sem streaming.
- `dev-cli-usage`: o medidor de consumo, no comando `orbita usage` e ao fim da revisão.

### Modified Capabilities
- `architecture-rules`: acréscimo de um requisito (a CLI só fala HTTP com o Gateway e nada de `src/` depende dela). Os requisitos existentes não mudam.

O Gateway não muda: `/v1/messages`, `/v1/models`, `/v1/usage` e `/dev/token` já existem e já têm spec (`gateway-messages`, `usage-meter`, `gateway-auth`).

## Fora de escopo e por quê

| Item | Por quê |
|---|---|
| Streaming na CLI | O Gateway recusa `stream: true` no MVA (`400 streaming_not_supported`). Streaming e tool use são a primeira entrega da Fase 1. |
| Claude Code, Codex e Cursor apontados para o Gateway | Pedem streaming por padrão e recebem `400`. Mesmo corte do item anterior. |
| Pastas, respeito ao `.gitignore` e estimativa de tokens e custo antes de enviar | Marcados em `docs/decisoes-mva.md` como melhoria se sobrar tempo. |
| Registro, catálogo, versionamento e permissões de Agentes | Fase 3 (ADR-003). No MVA o agente é um arquivo. |
| Fluxo de dispositivo do Keycloak e chaves pessoais | Fase 1. No MVA, `/dev/token` e `ORBITA_TOKEN`. |
| Aplicar sugestões ao código, abrir PR, agentes com ferramentas | O desafio pede o fluxo de revisão que "se sustenta", não um agente autônomo. |
| Distribuir a CLI como ferramenta global (`dotnet tool`) ou binário | A entrega é pelo Docker; `dotnet run` serve ao desenvolvimento. |
| Qualidade da revisão do modelo | É medida pelos evals (caso `dev-review-problema-real`), não por teste determinístico. |

## Histórias de usuário

1. **Como desenvolvedor, quero rodar `orbita review --diff HEAD~1` com arquivos de contexto, para receber uma revisão do meu diff sem sair do terminal.**
   - Critérios: a CLI lê o diff do repositório, anexa cada `--context` como texto, envia ao Gateway pelo SDK oficial (sem streaming) e imprime a revisão; sem diff, ou com ref inexistente, explica e sai com 1 sem chamar o Gateway; arquivo binário ou inexistente em `--context` é recusado antes de qualquer chamada.
2. **Como desenvolvedor, quero ver quanto da minha Cota e do Teto da equipe já gastei, ao fim de cada revisão e em `orbita usage`, para não estourar o orçamento sem perceber.**
   - Critérios: o medidor mostra gasto, reservado, limite e percentual de Cota e Teto, lidos de `GET /v1/usage`; a falha de leitura do medidor não esconde a revisão já entregue.
3. **Como desenvolvedor, quero que o agente de revisão seja um arquivo de instruções e alias que eu possa ler e editar, para entender o conceito de Agente sem catálogo nem burocracia.**
   - Critérios: `agents/definitions/code-review.md` define instruções e Alias de modelo; arquivo inválido (sem instruções, alias vazio) é recusado com mensagem que o nomeia; `--agent <arquivo>` troca o agente.
4. **Como desenvolvedor, quero mensagens claras quando o Gateway recusa o pedido (orçamento, limite de vazão, contexto grande, alias não permitido), para saber o que fazer em vez de ler um erro de HTTP.**
   - Critérios: cada código canônico tem mensagem em pt-BR com o `request_id`; a CLI sai com 2; o conteúdo do diff nunca aparece na mensagem de erro nem em log.
5. **Como avaliador do desafio, quero rodar a demonstração da Frente Dev só com Docker e sem chave, para ver o fluxo de ponta a ponta contra o Gateway.**
   - Critérios: `docker compose --profile dev-cli run --rm dev-cli review ...` funciona contra o Gateway do compose com o Simulated; o pedido aparece na auditoria com a Frente Dev; o consumo de Ana aparece em `orbita usage`.

## Impact

- **Novo:** `agents/Orbita.Dev.Cli` (projeto), `agents/definitions/code-review.md`, `infra/Dockerfile.dev-cli`, serviço `dev-cli` (perfil `dev-cli`) no compose.
- **Alterado:** `Orbita.sln`, `tests/*` (testes da CLI e regras de arquitetura), `AGENTS.md`, `README.md`, `docs/decisoes-mva.md`, `AI-LOG.md`.
- **Dependência:** pacote `Anthropic` `13.20.0` (já usado); nenhum pacote novo. O `git` entra na imagem do `dev-cli` (a CLI chama `git diff`).
- **Gateway:** nenhuma mudança em `src/`. Se um teste revelar defeito, corrige-se no código e na spec antes de seguir.
- **Risco:** o modelo real pode demorar mais que o timeout padrão do SDK com contextos grandes; o design define o timeout da CLI em configuração.
