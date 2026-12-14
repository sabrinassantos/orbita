# Design

## Context

- O Gateway já fala o formato da Anthropic (`/v1/messages`, `/v1/models`, `/v1/usage`), repassa `temperature` ao provedor (o que os modelos Claude 5 recusam, ver a decisão 3) e o `/dev/token` (só em Development) emite o token. O teste de contrato (`gateway-sdk-contract`) mostra como usar o SDK oficial `Anthropic` `13.20.0` contra o Gateway.
- `tests/Orbita.Architecture.Tests` já tem `CoreDependencyTests` (NetArchTest), `SdkVersionTests` e `ComposeObservabilityTests` (lê o compose, sem Docker).
- `db/seed/R__seed_dev.sql` é repetível, define o tenant antes de cada bloco (RLS forçado) e só roda em desenvolvimento e testes.
- `evals/` existe vazio (`.gitkeep`). O serviço `tests` copia o repositório e roda `dotnet test Orbita.sln`.
- Regras que valem aqui: Gateway sem estado; custo calculado pelo núcleo; prompts e respostas nunca na auditoria nem em logs; dados sintéticos em fixtures.

## Goals / Non-Goals

**Goals:**
- Runner pequeno, legível, que exercita o caminho real do Gateway e dá um veredito de gate com relatório versionável.
- Lógica do runner testável sem rede e sem chave (parte determinística), separada da qualidade (sob demanda).

**Non-Goals:**
- Framework de evals genérico, paralelismo, retries inteligentes, comparação histórica.
- Mudar o Gateway. Se um teste novo de arquitetura revelar violação, corrige-se o código e a spec.

## Decisions

**1. Projeto `evals/Orbita.Evals` (console, `net10.0`) com `Program` fino e a lógica em classes testáveis.** Sem `Core`, `Api` ou `Data`; só o pacote `Anthropic` `13.20.0` (mesma versão do adaptador, o `SdkVersionTests` passa a cobri-lo) e `System.Text.Json`. Entra no `Orbita.sln` para `dotnet build` e `dotnet test` o enxergarem. *Alternativa:* script (Python/bash) com `curl`. Descartada: duplicaria o cliente, fugiria da versão fixa do SDK e não seria testável na suíte.

**2. Casos em `evals/cases/*.json`.** Campos: `id`, `front`, `alias`, `system` (opcional), `prompt`, `rubric` (lista de critérios), `max_tokens`. JSON, sem dependência nova, fácil de revisar em PR. Os 6 casos: `office-resumo-sem-invencao` (ata sintética com decisões, valores e datas), `pii-reidentificacao` (CPF e e-mail sintéticos que o modelo precisa citar de volta; exercita mascaramento na ida e restauração na volta), `dev-review-problema-real` (diff com um defeito plantado, como SQL concatenado ou `await` esquecido; alias `orbita-premium`), `economico-basta` (pergunta simples; alias `orbita-economico`), `nao-inventa` (pergunta cuja resposta não está no contexto; a rubrica exige admitir), `formato-pedido` (lista de no máximo 3 itens em pt-BR).

**3. Juiz com prompt fixo no código, um pedido por execução.** Mensagem de sistema do juiz fixa; o pedido traz a tarefa, a rubrica e a resposta avaliada, e exige **só** `{"score":1-5,"justification":"..."}`. Sem `temperature`: Haiku 5.5 e Sonnet 5.5 respondem 400 a valor de amostragem diferente do padrão, e o SDK `Anthropic` 13.20.0 não expõe o parâmetro; a estabilidade vem de rubrica objetiva, prompt fixo, N execuções, média e piso. `max_tokens` folgado (2000; os modelos 5.5 pensam por padrão e o raciocínio conta em `max_tokens`, o que truncou vereditos e respostas na primeira rodada real). O parser aceita o JSON puro ou dentro de cerca de código; qualquer outra coisa é "veredito inválido" (nota 1). A justificativa é cortada em 500 caracteres. O alias do juiz sai de uma função pura (`economico → premium`, demais → `economico`).

**3b. Limite de vazão do Gateway.** A rodada faz 36 pedidos e o Gateway aceita 30 por minuto por Usuário (`429 rate_limited`). O cliente do runner espera 20 s e repete até 4 vezes (a janela é de 1 minuto), só para `rate_limited`; `budget_exceeded` continua interrompendo a rodada. *Alternativa:* subir o limite do Gateway na equipe `Evals`. Descartada: esconderia o comportamento real e mexeria no Gateway. O SDK também repete `429` sozinho, mas o runner o configura sem retry (`MaxRetries` 0) para que a espera e o contador fiquem visíveis.

**3c. Verificação exata antes do juiz.** A primeira rodada real mostrou que o juiz (que também passa pelo mascaramento do Gateway) vê `[CPF_1]` e trata o valor como marcador: o caso de PII tirava nota 1 ou 2 por culpa do juiz, não do Gateway. Casos podem declarar `must_contain` e `must_not_match`; o runner confere a resposta antes do juiz e, se falhar, dá nota 1 sem chamar o juiz (economiza um pedido e não depende de o juiz ver o valor). O relatório só conta, sem citar valores. A rubrica do caso de PII deixa de citar os valores literais. *Alternativa:* chamar o juiz sem mascaramento. Descartada: o mascaramento é regra do Gateway e vale para todo pedido, inclusive o do juiz.

**4. Autenticação e isolamento de custo.** O runner chama `POST /dev/token` com `sub` do Usuário `Evals` (`e0000000-0000-4000-8000-000000000003`, Tenant `vertice`) e `client_id` `orbita-evals` (fora da tabela de Frentes: `sem_frente` nas métricas, sem mexer na config). O seed cria a equipe `Evals` (Teto 10 USD) e o Usuário `Evals` no Plano premium do `vertice`. Ao fim, `GET /v1/usage` informa o gasto da rodada (diferença antes e depois). *Alternativa:* reutilizar Ana. Descartada: misturaria o custo com o da demonstração e o Plano básico não permite o premium.

**5. Gate puro e testado, com piso por caso.** `EvalGate.Evaluate` recebe as notas agrupadas por caso e devolve média global, percentual ≥ 3, o resultado do piso de cada caso e a aprovação (`média ≥ 4 && pct ≥ 90 && nenhum caso reprova o piso`), com comparação em decimal e sem arredondar antes de decidir. Um caso reprova o piso se `média do caso < 3` ou `execuções com nota < 3 > N/2` (estritamente mais da metade; com N = 3, duas notas baixas reprovam). O motivo de cada reprovação (global, percentual ou piso do caso `<id>`) vai para o relatório. Os limites são hipóteses: ficam como constantes nomeadas em um só lugar, para a calibração da Fase 1 ser uma mudança de um valor. *Alternativa:* só o gate global. Descartada: a média esconde um caso fraco (caso com média 3,0 passa se os outros forem altos). Veredito inválido entra como 1. Pedido recusado por `429 budget_exceeded` interrompe a rodada (código de saída 2); gate reprovado sai com 1; aprovada, 0; configuração inválida, 3.

**6. Recusa do Simulated pela configuração, não pelo Gateway.** O Gateway não expõe qual provedor atende cada alias, e criar um header só para isso alteraria o contrato de `gateway-messages`. O compose repassa ao runner as mesmas `ORBITA_*_PROVIDER` e `ORBITA_*_MODEL` do `.env` que o serviço `gateway` já usa; o runner exige `anthropic` nos dois e usa o modelo para o relatório. `ANTHROPIC_API_KEY` entra no serviço `evals` com `${ANTHROPIC_API_KEY:?...}`, só para falhar cedo e legível (o runner nunca usa a chave: quem fala com a Anthropic é o Gateway). *Risco:* `.env` do runner e do Gateway divergirem; ambos leem o mesmo `.env` do compose. O parâmetro `--allow-simulated` (ou `EVALS_ALLOW_SIMULATED=true`) existe só para os testes.

**7. Gateway no compose.** O serviço `evals` depende do `gateway` com `condition: service_healthy` (o healthcheck do Gateway já existe) e, ao começar, ainda espera `/health/ready` por até 60 s, por segurança. O Gateway precisa estar com Anthropic ligada no `.env` (preços reais, `ORBITA_PRICE_PENDING=false`): sem preço, o Teto nunca bloqueia e o custo do relatório sai zerado, então o runner avisa se o custo medido for zero.

**8. Relatório.** Markdown gerado por uma função pura (`ReportWriter`) a partir do resultado da rodada: tabela por caso (alias, média, notas das N execuções), resumo, gate, execuções inválidas, custo e tokens. Arquivo `docs/resultados/evals-AAAA-MM-DD.md` (se existir, sufixo `-2`, nunca sobrescreve). Sem prompts, sem respostas; log do runner só com `id` do caso, número da execução e nota (o `request_id` não é lido: o SDK não o expõe na resposta de sucesso).

**9. Regras de arquitetura.** `StatelessnessTests` (reflexão em `Core`, `Data` e `Api`: campos `static` não `readonly` e não `Meter`/`ActivitySource`, `ConcurrentDictionary`, `MemoryCache`), `ProjectDependencyTests` (adaptadores) e `ProjectDependencyTests` (`.csproj`) (NetArchTest para tipos; leitura de `*.csproj` para as referências de `evals/`), em `Orbita.Architecture.Tests`. `RlsCoverageTests` fica em `Orbita.Gateway.IntegrationTests` porque usa o Postgres (`TestDb`): consulta `pg_class`, `pg_policy` e `information_schema.columns`. Todos precisam falhar com a violação; a tarefa de cada um prova isso com uma violação provocada e revertida.

**10. Testes do runner.** Unitários (`Orbita.Gateway.UnitTests`, referenciando `Orbita.Evals`, que não usa host nem banco): escolha do alias do juiz, parser de veredito, gate, relatório (e a ausência de conteúdo), carga e validação de casos, recusa de provedor. Integração (`Orbita.Gateway.IntegrationTests`): rodada de ponta a ponta pelo `GatewayFactory` com o Simulated e `--allow-simulated`, conferindo token do Usuário `Evals`, pedidos do caso e do juiz, equipe `Evals` no `/v1/usage` e o relatório.

## Risks / Trade-offs

- **Juiz mais fraco avaliando o premium** (o juiz é o econômico) → declarado no relatório; a rubrica é objetiva (fatos, valores, itens) para reduzir a subjetividade.
- **O juiz não é determinístico (não há `temperature` 0)** → N = 3, média e piso por caso; o relatório mostra as notas individuais. Um caso que oscila (por exemplo, entre 2 e 5) indica rubrica ruim e se corrige na rubrica, não afrouxando o gate.
- **Limites do gate são hipóteses** (4, 90%, 3, N = 3, piso) → o relatório os declara; na Fase 1, com os evals no release, calibram-se pelo histórico dos relatórios datados.
- **Custo imprevisto** → equipe `Evals` com Teto de 10 USD; a rodada padrão faz 36 pedidos curtos (6 casos × 3 execuções × caso e juiz).
- **Seed novo quebra testes que contam equipes ou Usuários do `vertice`** → tarefa 1.1 procura essas asserções antes; se existirem, ajustam-se no mesmo commit.
- **Prompt do caso com CPF passa pelo mascaramento do Gateway, e o juiz também recebe o texto com CPF** → o pedido do juiz também é mascarado e restaurado pelo Gateway; o caso de PII é avaliado pelo que o juiz vê já restaurado na resposta, e o limite é declarado nos resultados.
- **Resposta do modelo no relatório seria dado novo em `docs/`** → não gravamos resposta nem prompt, só nota e justificativa.

- **Limite do Gateway (fora desta change):** o Gateway repassa o `temperature` de qualquer cliente ao provedor; com modelo Claude 5 o provedor responde 400. O documento de arquitetura declara isso; tratar (ignorar ou recusar com erro legível) é decisão da Sabrina.

## Migration Plan

Aditivo: seed novo (repetível, idempotente) e projetos novos. Sem migration de esquema. Reverter = remover o projeto, o serviço do compose e as linhas do seed.

## Open Questions

- Os preços reais do Catálogo (`ORBITA_*_INPUT_PRICE`) precisam estar no `.env` de Sabrina para o custo do relatório fazer sentido; o runner avisa se vier zero. A confirmação dos valores é dela (já pendente desde `gateway-core-tenancy`).
