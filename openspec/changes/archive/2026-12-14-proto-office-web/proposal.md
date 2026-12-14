# Proposal

## Why

O desafio pede, na Parte 2, um **protótipo mínimo que funcione** para a Frente Office, **sobre o Gateway construído**. O fluxo já está desenhado em `docs/flows/fluxo-office.html` (resumir uma ata com dados pessoais), mas `web/office/` está vazio. Sem o protótipo, a Frente Office não prova nada: nem que uma Aplicação cliente de navegador usa o Gateway com a identidade `orbita-office`, nem que o Mascaramento de PII aparece para quem usa (o CPF vai ao modelo como token e volta restaurado), nem que o medidor de consumo (`GET /v1/usage`) serve a quem escreve documentos. Esta change (8 de 8) entrega a **página do Office**, em versão mínima, e fecha a ordem de changes do MVA.

## What Changes

- **Página estática em `web/office/`** (`index.html`, `office.js`, `office-core.js` e `office.css`), sem framework, sem build, sem CDN e sem fonte externa. O Gateway a serve em `/office/`, no mesmo origin do `/v1/*`, então não há CORS.
- **Resumir um texto:** a pessoa cola um texto ou anexa `.txt`, `.md` ou `.csv` (até 200 KB; o texto é lido no navegador), clica em resumir e recebe o resumo. O pedido vai a `POST /v1/messages` com o alias `orbita-auto`, **sem streaming**, e as instruções do resumo ficam no `office-core.js` (a página é a "aplicação"; não há Agente publicável no Office no MVA).
- **Usuário de teste:** um seletor Ana ou Bruno. A página pede o token em `POST /dev/token` com `client_id` `orbita-office` (o `azp` que o Gateway mapeia para a Frente Office). Trocar de Usuário pede outro token e atualiza o medidor.
- **Medidor de consumo:** Cota e Teto da equipe lidos de `GET /v1/usage`, mostrados ao abrir a página, ao trocar de Usuário e depois de cada resumo (com sucesso ou recusa).
- **Avisos e erros legíveis:** `x-orbita-budget-warning` e `x-orbita-route-warning` viram avisos em pt-BR; os códigos canônicos de erro (`budget_exceeded`, `rate_limited`, `context_too_large`, `alias_not_allowed`, `user_not_provisioned`, 5xx) viram mensagem com o `request_id`.
- **Servir pelo Gateway:** `Orbita.Gateway.Api` publica `web/office/` e a serve como arquivos estáticos em `/office/`, sem exigir token (a página não tem segredo; os dados vêm das chamadas autenticadas). Só muda a `Api` (arquivo de projeto e `Program.cs`); o `Dockerfile.gateway` não precisa mudar.
- **Testes:** integração (a página é servida, não referencia recurso externo, e o fluxo que ela faz funciona de ponta a ponta no Gateway com o Simulated) e unitário (o que for lógica em C#; ver design).
- **Documentação:** `README.md` (a demonstração da Frente Office), `AGENTS.md` (Comandos), `docs/decisoes-mva.md`, `docs/arquitetura/arquitetura.md` e `AI-LOG.md`.

## Decisões de `docs/decisoes-mva.md` que a change implementa

- "Protótipos, Office": página HTML e JS estática servida pelo Gateway, sem framework; fluxo de resumir uma ata ou documento com dados pessoais; anexa `.txt`, `.md` e `.csv` até 200 KB com o texto extraído no navegador; seletor de Usuário de teste; medidor de consumo lido de `GET /v1/usage`; fica em `web/office/`. `.docx` só se sobrar tempo (**não entra**); PDF, imagem e `.xlsx` ficam no roadmap.
- "Identidade": a Frente vem do `azp` (`orbita-office` → Office); o `sub` é opaco e estável (UUIDs fixos de Ana e Bruno).
- "Streaming": o Office usa resposta sem streaming, então a restauração da PII aparece no fluxo.
- ADR-003: nenhuma Frente chama um Provedor diretamente; toda chamada de modelo passa pelo Gateway.

**Decisões novas (registrar em `docs/decisoes-mva.md` ao aplicar):**

| Decisão | Por quê |
|---|---|
| A página pede `orbita-auto`, não um alias fixo | Mesmo motivo da CLI Dev: Ana (Plano básico) receberia `403 alias_not_allowed` com `orbita-premium`. Com `orbita-auto`, um texto grande vai ao premium para quem pode e cai no econômico (com aviso) para quem não pode. |
| O Office não conhece o `MaxInputTokens` | O limite é do Catálogo. A página só limita o arquivo a 200 KB (decisão do MVA) e repassa a recusa `context_too_large` do Gateway como mensagem. Não duplica o estimador. |
| O Gateway serve a página em `/office/`, sem autenticação e em qualquer ambiente | Mesmo origin elimina CORS e deixa o `docker compose up` ser a demonstração. A página é estática e sem segredo. Fora de `Development` não existe `/dev/token`, e a página mostra "emissor de desenvolvimento indisponível"; com o Keycloak (Fase 1) o login entra no lugar do seletor. |
| O texto da pessoa nunca é guardado no navegador | Sem `localStorage`, `sessionStorage` nem `console.log` do conteúdo; o token fica só em memória. Alinha com "o conteúdo de prompts e respostas nunca é gravado". |
| Texto colado também vale, além do anexo | O desafio fala em "resumir um documento"; colar é o caminho mais curto para a demonstração e usa o mesmo limite de 200 KB. |

## Capabilities

### New Capabilities
- `office-web-serving`: o Gateway publica e serve `web/office/` em `/office/`, sem recurso externo, e a página se identifica como Frente Office.
- `office-web-summary`: o fluxo de resumir (colar ou anexar, limites e validações no navegador, pedido sem streaming, resumo com a PII restaurada, avisos e erros legíveis).
- `office-web-usage`: o seletor de Usuário de teste e o medidor de consumo (Cota e Teto da equipe).

### Modified Capabilities
- Nenhuma. Nenhum requisito do Gateway muda; a página só consome `/dev/token`, `/v1/messages` e `/v1/usage`.

## Fora de escopo e por quê

- **`.docx`, PDF, imagem e `.xlsx`:** `.docx` era "só se sobrar tempo" e exigiria descompactar o zip no navegador (sem biblioteca, ou com uma dependência nova); os outros estão no roadmap.
- **Streaming no Office:** o MVA não restaura PII no streaming (decisão fechada).
- **Login real e Keycloak:** Fase 1. O seletor de Usuário de teste é o substituto de desenvolvimento.
- **Histórico de resumos, salvar, exportar, copiar para outro app:** nada de conteúdo guardado; só o botão de copiar o resumo, se couber.
- **Teste de navegador automatizado (Playwright, Selenium):** peso e tempo de imagem fora de proporção para o prazo. A verificação do navegador é manual e fica registrada na seção de verificação das tarefas.
- **CSP e cabeçalhos de segurança do Gateway:** a página não carrega nada externo (testado), o que cobre o risco do MVA; endurecer cabeçalhos é Fase 1.

## Histórias de usuário

1. Como **pessoa do Office**, quero colar ou anexar uma ata e receber um resumo, para ganhar tempo, sem me preocupar com dados pessoais indo ao modelo.
2. Como **pessoa do Office**, quero ver quanto da minha Cota e do Teto da minha equipe já consumi.
3. Como **pessoa do Office**, quero mensagens claras quando o pedido é recusado (orçamento, limite, texto grande), em vez de um erro técnico.
4. Como **avaliador do desafio**, quero abrir a página com `docker compose up --build`, sem chave e sem instalar nada, e ver o fluxo funcionar com Ana e com Bruno.
5. Como **mantenedor**, quero que a página não envie nem guarde conteúdo fora do pedido ao Gateway e não dependa de recurso externo.

## Impact

- **Código:** `web/office/*` (novo); `src/Orbita.Gateway.Api` (arquivo de projeto e `Program.cs`: arquivos estáticos).
- **Testes:** novos em `tests/Orbita.Gateway.IntegrationTests` e, se houver lógica em C#, em `tests/Orbita.Gateway.UnitTests`.
- **Docs:** `README.md`, `AGENTS.md`, `docs/decisoes-mva.md`, `docs/arquitetura/arquitetura.md`, `docs/flows/README.md` (se preciso), `AI-LOG.md`.
- **Compose e Dockerfile:** sem mudança prevista (o `Dockerfile.gateway` copia o repositório inteiro e publica a `Api`).
