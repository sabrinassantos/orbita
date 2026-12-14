# Proposal

## Why

Os testes automatizados do Gateway provam o que é **determinístico** (rota, cota, teto, isolamento, PII, auditoria), sempre contra o adaptador Simulated. Nada prova que as **respostas reais** continuam boas: o resumo do Office preserva os fatos, o CPF reidentificado volta certo, o econômico basta para um prompt simples. A troca de modelo ou de preço no Catálogo (ADR-001) muda a qualidade sem mudar uma linha de código, e o desafio pede evals. Esta change (6 de 8) entrega os **evals com modelo juiz** e fecha as regras de **arquitetura** que ainda estão só em prosa no `AGENTS.md`.

## What Changes

- **Evals com juiz (novo projeto `evals/Orbita.Evals`, console .NET):** lê casos de `evals/cases/`, chama o Gateway pelo SDK oficial da Anthropic (o mesmo pacote e versão do adaptador), pede a nota a um modelo juiz com rubrica (sem `temperature`: os modelos Claude 5 recusam parâmetro de amostragem), repete cada caso N vezes e confere o **gate** (nota média ≥ 4, ≥ 90% das execuções com nota ≥ 3 e **piso por caso**: nenhum caso com média < 3 nem com mais da metade das execuções abaixo de 3). Roda **sob demanda**, não no CI.
- **6 casos** (corte de 12/12: "evals enxutos, 5 a 6 casos"; o texto antigo de `docs/decisoes-mva.md` falava em cerca de 10): resumo do Office sem inventar, reidentificação de CPF e e-mail, review do Dev que acha o problema real do diff, econômico basta para prompt simples, admissão de que não sabe (não inventa), e formato pedido respeitado.
- **Equipe `Evals` no seed** (Tenant `vertice`, Teto da equipe próprio, Usuário `Evals` com Plano premium): o custo dos evals fica isolado e o caminho é o real (token, Plano, Reserva, Liquidação, mascaramento, auditoria).
- **Resultado em `docs/resultados/evals-<data>.md`** (nota por caso, média, aprovação, custo, versão do Catálogo), sem o texto dos prompts e das respostas.
- **Compose:** perfil `evals` (`docker compose --profile evals run --rm --build evals`), que exige `ANTHROPIC_API_KEY` e recusa rodar contra o Simulated.
- **Regras de arquitetura novas** (`Orbita.Architecture.Tests` e um teste de esquema no `IntegrationTests`): Gateway sem estado em memória, adaptadores sem referência entre si, nenhum projeto de `src/` referencia `evals/`, e toda tabela com `tenant_id` e RLS forçado. A regra "Core sem pacote de provedor, EF Core e Npgsql" já existe e não muda.
- **Documentação:** `AGENTS.md` (seção Comandos, "Evals"), `README.md`, `docs/decisoes-mva.md` (número de casos e definição do gate) e `AI-LOG.md`.

## Decisões de `docs/decisoes-mva.md` que a change implementa

- "Testes e evals": juiz LLM com rubrica, nota de 1 a 5 e justificativa, alias do juiz diferente do avaliado (a exigência de `temperature` 0 cai, ver as decisões novas); execução sob demanda com chave real, passando pelo Gateway numa equipe `Evals`; gate de média 4 e 90% com nota 3 ou mais, em N execuções por caso (o piso por caso é decisão nova desta change); resultados em `docs/`.
- "Corte do prazo": evals enxutos (5 a 6 casos); perfil `evals` do compose.
- "Regras de código" do `AGENTS.md`: Gateway sem estado, toda tabela com `tenant_id` e RLS.

**Decisões novas (registrar em `docs/decisoes-mva.md` ao aplicar):**

| Decisão | Por quê |
|---|---|
| 6 casos, não 10 | O corte de 12/12 vale sobre o texto anterior; o custo e o tempo de revisão de 10 rubricas não cabem no prazo. |
| O gate conta **execuções** (caso × repetição), não casos | Com 6 casos, "90% dos casos" exigiria 6 de 6; sobre 18 execuções (3 por caso) tolera uma nota baixa isolada sem esconder um caso que falha sempre (a média o pega). |
| N = 3 por padrão (`EVALS_RUNS`) | Mede a variação sem triplicar o custo além do necessário. |
| Alias do juiz é o **outro** alias do avaliado (`orbita-economico` avaliado → juiz `orbita-premium`; o resto → juiz `orbita-economico`) | Cumpre "alias diferente" com os dois aliases do MVA; o limite (juiz mais fraco avaliando o premium) é declarado nos resultados. |
| **Piso por caso** além do gate global: reprova o caso com média < 3 ou com mais da metade das execuções abaixo de 3 | A média global esconde um caso fraco (um caso com média 3,0 passa se os outros forem altos). O piso é uma função pura de poucas linhas. |
| Os limites do gate (4, 90%, 3, N = 3) são **hipóteses** | O primeiro uso calibra; na Fase 1, com os evals no release, os limites são recalibrados pelo histórico dos relatórios datados. O relatório declara isso. |
| **Sem `temperature` 0** (muda a decisão de `docs/decisoes-mva.md`) | Haiku 5.5 e Sonnet 5.5 respondem 400 a valor de amostragem diferente do padrão, e a partir de 21/10/2026 todo modelo responde 400 a `temperature`, `top_p` e `top_k`; o SDK `Anthropic` 13.20.0 já nem expõe `Temperature`. A estabilidade vem da rubrica objetiva, do prompt fixo, de N execuções, da média e do piso por caso. O relatório declara que o juiz não é determinístico. |
| Saída inválida do juiz conta como nota 1 e aparece no relatório | Descartar esconderia falha; repetir sem limite esconderia custo. |
| O runner é um cliente HTTP puro (SDK), sem referência a `Core` ou `Api` | Prova que os evals usam o caminho real e não um atalho. |

## Capabilities

### New Capabilities
- `quality-evals`: execução sob demanda dos evals com juiz pelo Gateway, equipe `Evals`, rubrica, gate, repetições e relatório sem conteúdo.
- `architecture-rules`: regras de estrutura que o build verifica (sem estado, adaptadores independentes, `evals/` fora de `src/`, RLS em toda tabela).

### Modified Capabilities

Nenhuma. A regra de dependência do Core já está nas specs `anthropic-provider`, `feature-flags` e `gateway-messages`.

## Fora de escopo e por quê

| Item | Por quê |
|---|---|
| Evals no CI ou a cada commit | Custam dinheiro e dependem de chave; "evals no processo de release" é da Fase 1. |
| Os evals medirem a qualidade do **Simulated** | Resposta fixa não mede nada; o runner recusa o Simulated. |
| Comparar modelos lado a lado, painel de tendência | Cada relatório fica datado em `docs/resultados/`; comparação histórica é Fase 1. |
| Juiz de outro provedor | O MVA só tem a Anthropic como provedor real (ADR-001). |
| Casos de `orbita-auto` e de streaming | Rota é determinística (testada); streaming não existe no MVA. |
| Reaplicar a regra do Core | Já coberta por `CoreDependencyTests`. |
| Corrigir qualidade abaixo do gate | Se o gate falhar, o relatório diz; ajuste de prompt ou de modelo é decisão da Sabrina. |

## Histórias de usuário

1. **Como desenvolvedor, quero rodar os evals sob demanda e receber nota por caso, média e se o gate passou, para saber se uma troca de modelo ou de Catálogo piorou a qualidade.**
   - Critérios: `docker compose --profile evals run --rm --build evals` termina com código 0 se o gate (global e piso por caso) passa e diferente de 0 se falha; o relatório é gravado em `docs/resultados/`, mostra as notas individuais de cada caso e marca os casos que reprovam o piso; sem `ANTHROPIC_API_KEY` o comando falha com mensagem clara, sem gastar nada.
2. **Como operação da Órbita, quero que os evals passem pelo Gateway numa equipe `Evals` com Teto próprio, para o custo ficar isolado e o teste exercitar o caminho real.**
   - Critérios: os pedidos usam o token de um Usuário da equipe `Evals`; o custo aparece em `GET /v1/usage` dessa equipe, não na de Ana ou Bruno; esgotar o Teto interrompe a rodada com erro explicado.
3. **Como desenvolvedor, quero um juiz com rubrica objetiva e alias diferente do avaliado, para reduzir o viés de autoavaliação e ter notas justificadas e estáveis (por repetição, média e piso, e não por `temperature`).**
   - Critérios: cada nota vem com justificativa; saída inválida do juiz é nota 1 e fica visível; o relatório não grava prompts nem respostas.
4. **Como desenvolvedor, quero que o build recuse mudanças que quebrem a estrutura (estado em memória, adaptador dependendo de adaptador, tabela sem RLS), para as regras do `AGENTS.md` não dependerem de revisão manual.**
   - Critérios: cada regra tem teste que falha com a violação e passa sem ela, no serviço `tests`, sem chave.

## Impact

- **Novo:** `evals/Orbita.Evals` (projeto e `cases/`), `infra/Dockerfile.evals`, serviço `evals` no compose, `docs/resultados/`.
- **Alterado:** `db/seed/R__seed_dev.sql` (equipe e Usuário `Evals`), `Orbita.sln`, `tests/*` (regras novas e testes do runner), `.env.example`, `AGENTS.md`, `README.md`, `docs/decisoes-mva.md`, `AI-LOG.md`.
- **Dependência:** pacote `Anthropic` `13.20.0` (já usado), sem pacote novo. Nenhuma mudança no código de `src/`, salvo violação que um teste novo revele (corrige-se no código e na spec).
- **Risco:** o seed novo pode quebrar testes que contam equipes ou Usuários do Tenant `vertice`; a tarefa 1.1 confere antes.
