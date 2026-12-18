# Arquitetura da Órbita

Documento de arquitetura da Parte 3 do desafio. O desenho está em [arquitetura-orbita.html](arquitetura-orbita.html); as decisões fechadas ficam em [../decisoes-mva.md](../decisoes-mva.md) e nos ADRs em [../adr/](../adr/). O roadmap está em [../roadmap/roadmap.md](../roadmap/roadmap.md).

## 1. Visão

A Órbita é uma plataforma de IA com três Frentes (Office, Dev e Gateway) que roda na Vértice e deve virar produto para outras empresas em 12 meses. A regra central é o ADR-003: **o que é igual para as três Frentes é construído uma vez; cada Frente só implementa o que é dela.** Nenhuma Frente chama um Provedor de modelo diretamente: toda chamada passa pelo Gateway.

### Compartilhado

| Capacidade | Como é no MVA | Decisão |
|---|---|---|
| Identidade | JWT validado por OIDC (`Authority` e `Audience` configuráveis). O emissor local de desenvolvimento assina em RS256; trocar para o Keycloak é só configuração | `decisoes-mva.md` (seção Identidade) |
| Tenants, equipes, Planos | Postgres com `tenant_id` em toda tabela e RLS forçado. Equipe e Plano vêm do banco pelo `sub`, nunca do token | ADR-002 |
| Gateway | .NET, sem estado, formato da API da Anthropic na entrada, rota entre `orbita-economico` e `orbita-premium`, Mascaramento de PII, orçamento por Equipe com aviso e bloqueio | ADR-001 |
| Auditoria | Uma linha por pedido, só insert, sem conteúdo de prompt ou resposta, imutável para a aplicação por privilégio, trigger e RLS | ADR-004 |
| Observabilidade | OpenTelemetry (custo, tokens e latência por Tenant, Equipe e Frente) enviado a um Aspire Dashboard no Compose | `decisoes-mva.md` |
| Avaliação de qualidade | 6 casos com juiz LLM, rubrica e nota de 1 a 5, sob demanda, passando pelo Gateway numa equipe `Evals`; gate global mais piso por caso; sem `temperature` 0 (os modelos Claude 5 recusam) | `decisoes-mva.md` |

### Específico de cada Frente

| Frente | O que é só dela |
|---|---|
| Office | Página estática (`web/office/`), servida pelo Gateway em `/office/` (mesmo origin, sem CORS): anexo de `.txt`, `.md` e `.csv` até 200 KB, seletor de usuário de teste, medidor de consumo |
| Dev | CLI .NET (`agents/`, executável `orbita`, SDK oficial da Anthropic, sem streaming): `orbita review` (diff do Git e arquivos de contexto de texto) e `orbita usage` (medidor de Cota e Teto da equipe), com o Agente definido por um arquivo de instruções e alias de modelo |
| Gateway | É a própria plataforma comum. Quem chama o Gateway direto (SDK, Claude Code) fica sem Frente |

A Frente é identificada pelo claim `azp` do token (`orbita-office`, `orbita-dev`) e vai para a auditoria e as métricas. Um `azp` desconhecido é aceito, com `frente = null` e o rótulo `sem_frente`.

## 2. Decisões principais e o que foi trocado por elas

| Decisão | O que ganhamos | O que pagamos |
|---|---|---|
| **Núcleo sobre `IChatClient` e adaptadores por provedor** (ADR-001) | Trocar de provedor é configuração; PII, orçamento e auditoria são escritos uma vez; independência provada por teste de arquitetura | Uma tradução a mais por chamada; recursos exclusivos de um provedor ficam atrás de uma porta de escape; dependência da evolução do Microsoft.Extensions.AI |
| **Um Postgres com `tenant_id` e RLS, em vez de banco por Tenant** (ADR-002) | Operação simples para o time pequeno; isolamento garantido pelo banco, com testes em API e em banco; o filtro só no código foi descartado, porque um `WHERE` esquecido vaza dados e o RLS é a segunda barreira | Sem as regras do ADR-002 o RLS falha em silêncio (`tenant_id` definido dentro da transação, papel da aplicação sem ser dono, `FORCE ROW LEVEL SECURITY` e teste de conexão reaproveitada); banco ou schema por Tenant multiplica migrações e operação, e fica como reforço quando um cliente exigir isolamento físico |
| **Plataforma comum com Agente como unidade publicável** (ADR-003) | Não duplica identidade, observabilidade e avaliação ao passar de 1 para 20 Tenants | No MVA não há catálogo nem governança de Agentes (o Dev usa um arquivo simples e o Office chama o Gateway direto); o detalhe de publicação fica para a Fase 3 |
| **Auditoria imutável garantida pelo banco** (ADR-004) | A aplicação não consegue alterar nem apagar a trilha | Superusuário e DBA ainda conseguem (o dono da tabela pode desabilitar os gatilhos), e a prova de adulteração fica para a Fase 1. Se o banco de auditoria cair, os pedidos bloqueados falham (falha fechada), e o pedido já atendido gera uma lacuna rastreável no log em vez de perder a resposta |
| **Reserva atômica de orçamento no Postgres** (`SELECT ... FOR UPDATE`) | Dois pedidos simultâneos nunca estouram o Teto da equipe; Gateway continua sem estado | Exige SQL cru no trecho crítico e teste de concorrência contra Postgres real |
| **Rota determinística, sem chamar outro modelo** | Previsível, testável e sem custo extra | Regra simples (prompt acima de 2.000 tokens ou uso de `tools` vai para o premium); classificador só na Fase 3 |
| **Sem streaming no MVA** | Corte de escopo para caber em uma semana, mantendo o que o desafio exige | Claude Code, Codex e Cursor recebem `400 streaming_not_supported` até a Fase 1 |

## 3. Simples de propósito (MVA) e o que reforçar de 1 para 20 clientes

Os números são hipóteses; o piloto calibra.

| Hoje (MVA) | Reforço para 20 clientes | Sinal de que chegou a hora |
|---|---|---|
| Catálogo em `appsettings.json` | Catálogo em banco, editável por Tenant | Primeiro cliente querendo trazer o próprio provedor ou chave (BYOK) |
| Um provedor por alias | Failover e balanceamento entre provedores | Primeiro incidente de indisponibilidade afetando clientes |
| Só o formato da Anthropic na entrada | Adaptador no formato OpenAI, em projeto próprio | Primeiro cliente com ferramentas que só falam o formato OpenAI |
| Rate limit e limite de simultâneos por Usuário, contados no Postgres | Teto agregado por Tenant, limite por Plano, contador atômico ou Redis | Primeiro SLA contratado, ou folga observada acima do tolerável |
| Sem idempotência (pedido repetido é cobrado duas vezes) | `Idempotency-Key` opcional, com `409` e `422` | Retries do cliente acima de um limite no piloto, ou o faturamento por uso |
| Auditoria em uma tabela | Particionar por tempo | Mais de 100 milhões de linhas |
| Orçamento calculado no Postgres a cada pedido | Cache de contadores com reconciliação | p95 da Reserva acima de 50 ms |
| Uma instância do Gateway | Escala horizontal (o Gateway já é sem estado) | Primeiro SLA contratado |
| Emissor de desenvolvimento, com `azp` falsificável | Keycloak real; depois um realm por Tenant | Piloto na Vértice (Fase 1); realm por Tenant no primeiro cliente com SSO próprio |
| Aspire Dashboard, em memória e sem alertas | Painéis de custo em Grafana, com persistência, retenção e alertas | Piloto na Vértice (Fase 1) |
| Auditoria imutável só para a aplicação | Cópia externa com bloqueio de escrita e checkpoints assinados por lote | Piloto na Vértice (Fase 1) |

## 4. Limites declarados do MVA

Entrega parcial documentada, como o desafio permite.

- **Streaming e tool use:** `stream: true` recebe `400 streaming_not_supported`. O `tools` serve só de sinal da Rota e não é encaminhado ao Provedor. A demonstração do Dev é a CLI `orbita review`; a do Office é a tela estática.
- **CLI Dev:** não conhece o `MaxInputTokens` (é do Catálogo e não é exposto): um diff grande recebe `400 context_too_large` do Gateway, traduzido em mensagem. Não repete pedidos sozinha, porque sem idempotência cada repetição seria outro gasto. Sem pastas, `.gitignore` nem estimativa de tokens antes de enviar. Usuários de teste (`ana`, `bruno`) e `/dev/token` só em desenvolvimento; `ORBITA_TOKEN` é o caminho para o Keycloak.
- **Frente falsificável:** o `/dev/token` aceita qualquer `client_id`. A garantia de que o `azp` não é falsificável vale com o Keycloak.
- **Papel no token:** `role` (`member`, `tenant_admin`) vai no token, então revogar um admin só vale quando o token expira (até 8 horas no emissor de dev).
- **Auditoria:** imutável para a aplicação, não à prova de adulteração por quem administra o banco. Falha ao gravar a auditoria: o pedido bloqueado falha com `503 audit_unavailable` (falha fechada); o pedido que já chamou o Provedor tem uma segunda tentativa e, se persistir, devolve a resposta (ou o erro original do Provedor), a Reserva vence sozinha, o registro de contingência vai para o log (só metadados) e o custo desse pedido fica sem registro na trilha.
- **Rate limit:** sob concorrência pesada a contagem pode passar do limite por uma pequena folga.
- **Mascaramento:** por formato (CPF por extenso, com espaços ou quebrado em linhas não é detectado); no streaming só vai a máscara de ida, sem restauração na volta.
- **Juiz dos evals:** não é determinístico, porque Haiku 5.5 e Sonnet 5.5 recusam `temperature` (e, desde 21/10/2026, todo modelo recusa `temperature`, `top_p` e `top_k`). Com dois aliases, o econômico é julgado pelo premium e o premium, pelo econômico, ou seja, um juiz mais fraco avalia o premium. Os limites do gate (média 4, 90% com nota 3 ou mais, piso por caso) são hipóteses, calibradas na Fase 1 com o histórico dos relatórios.
- **`temperature` no Gateway:** o Gateway repassa o `temperature` de um cliente ao provedor; com modelo Claude 5 o cliente recebe o `400` do provedor. Ignorar o parâmetro ou recusá-lo com erro legível fica fora do MVA.
- **Idempotência:** ausente; um cliente que repete o pedido por timeout é cobrado duas vezes.
- **LGPD:** só os controles técnicos (mascaramento, auditoria sem conteúdo, isolamento). RIPD, base legal, política de retenção e contrato com o provedor ficam para a Fase 1, e a API da Anthropic é transferência internacional de dados.
- **Administração do Tenant:** a API de administração (`gateway-admin`) e a criação de usuários ficam fora do MVA; o seed cria os Tenants `vertice` e `acme`, a Ana e o Bruno.
- **Preços do catálogo:** valores reais precisam ser confirmados na página oficial de preços antes da demonstração; com preço zero o orçamento nunca bloqueia.

### Dívida técnica de código, declarada

Uma revisão de clean code e SOLID depois da entrega (`docs/relatorio-clean-code-solid.md`) separou o que foi corrigido do que ficou como dívida consciente.

**Já corrigido, sem mudar comportamento (suíte verde antes e depois):**
- Um tipo (ou grupo coeso de tipos) por arquivo no `Core` e no adaptador da Anthropic; `Pipeline.cs` deixou de ser um arquivo-cesto.
- A resiliência (timeout e retry) é montada na composição (`ResilientChatClientFactory`), não no passo `ProviderCallStep`; uso e custo ficam num passo próprio (`CostStep`); a estimativa de tokens também (`EstimateTokensStep`), e a regra de Rota virou uma função pura (`RouteResolver`) testável sem `RequestContext`.
- A exceção inesperada do Provedor deixa rastro no span e no log (`provider_call_failed`, com `request_id`, Provedor e o tipo da exceção); a primeira falha de gravação da auditoria, no span. Nunca a mensagem nem a pilha, que podem carregar trecho do corpo do Pedido.
- O `retry-after` do Provedor não passa mais por um `AsyncLocal` global: o handler HTTP (`RateLimitHandler`) troca o `429` por uma exceção tipada (`ProviderRateLimitedException`) que leva o valor junto, e o mapeamento a procura na cadeia de exceções. A regra "`tools` nunca vai ao Provedor" saiu do adaptador da Anthropic e está no `ProviderCallStep` (núcleo), valendo para qualquer adaptador; a spec `anthropic-provider` diz isso.
- `Errors` deixou de depender de `Budget` (sem ciclo entre as pastas); o limite do orçamento tem um só lugar que o conhece.
- O endpoint `/v1/messages` ficou mais curto (leitura do corpo em `AnthropicRequestReader`, resolução do usuário em um só lugar) e as respostas de `/v1/messages`, `/v1/models` e `/v1/usage` são tipos nomeados, com o mesmo JSON de antes. O corpo de entrada é lido para um DTO tipado (`AnthropicRequest`); só `system`, `content` e `tools`, que aceitam mais de uma forma, seguem como `JsonElement`. Efeito: campo com tipo errado (por exemplo `max_tokens` como texto) agora é 400, como na API da Anthropic, e não mais ignorado.
- `IBudgetLedger` perdeu a consulta de consumo (`IUsageReader`), a Reserva foi quebrada nas suas três etapas e Liquidação e liberação usam um só `UPDATE`.
- A ordem dos passos do pipeline, que é um contrato implícito, passou a ter teste (`PipelineOrderTests`). Análise de estilo no build (`.editorconfig`): `using` sem uso vira aviso.

**O que segue abaixo fica como está de propósito:** mexer nessas fronteiras antes de haver o motivo custa mais do que a dívida.

| Dívida | Por que ficou | Gatilho para tratar |
|---|---|---|
| `IBudgetLedger` ainda reúne Reserva, Liquidação e auditoria | A Liquidação e a linha de auditoria precisam ser gravadas na mesma transação (ADR-004); separar a interface sem separar a transação não ganha nada | A cópia externa da auditoria (Fase 1) tirar a auditoria do Postgres |
| `RequestContext` é estado mutável e os passos supõem a ordem (uso de `!`) | A ordem é fixa, está num só lugar e agora tem teste; os campos de orçamento já estão agrupados em `BudgetHold`; agrupar `Response`, `Usage` e `Cost` não compensa, porque passos diferentes os preenchem | O formato OpenAI na entrada (Fase 4) ou um passo novo que dependa de outro fora da sequência atual |
| `CanonicalError` ainda concentra as fábricas dos erros | Um só lugar para o vocabulário de erros, com códigos estáveis que testes e auditoria usam; dividir por área mudaria todos os pontos de chamada | O formato OpenAI na entrada (Fase 4) exigir mapeamento próprio de erros |
| Cinco serviços que só validam configuração na inicialização (`*StartupCheck`) | Falhar cedo foi a prioridade, e trocá-los por `ValidateOnStart` mudaria as mensagens que os testes de inicialização conferem | O Catálogo em banco (Fase 1): a validação passa a depender de dados e o padrão do .NET compensa |
| Validação de configuração devolve `IReadOnlyList<string>` em vários validadores | Um tipo comum só renomearia o mesmo padrão e mexeria em muitos testes | Quando um terceiro validador precisar de severidade (aviso e erro) além da lista |

## 5. Estratégia de testes

Testes e evals respondem a perguntas diferentes. **Testes** provam comportamento determinístico, rodam a cada commit contra o adaptador Simulated, sem chave e sem custo. **Evals** medem a qualidade das respostas com um modelo juiz, rodam sob demanda e exigem a chave real da Anthropic. O juiz não é determinístico (os modelos Claude 5 recusam `temperature`), então a nota se estabiliza por rubrica objetiva, N execuções por caso, média e um piso por caso: nenhum caso pode ter média abaixo de 3 nem mais da metade das execuções abaixo de 3, mesmo que a média geral passe.

| Tipo | O que prova | Projeto | Quando roda |
|---|---|---|---|
| Unitário | Regras isoladas: Mascaramento, rota, estimador de tokens, política de orçamento, catálogo e custo, resiliência frente ao provedor, erros canônicos | `Orbita.Gateway.UnitTests` | Todo commit |
| Integração | Colaboração real com Postgres: RLS, Reserva e Liquidação, auditoria imutável, autenticação, pipeline completo, feature flags, telemetria | `Orbita.Gateway.IntegrationTests` | Todo commit, no Docker |
| Isolamento entre Tenants | Um usuário nunca recebe dado de outro, em API e em banco | `IsolationTests`, `RlsTests` | Todo commit |
| Concorrência | Reserva atômica e limites de vazão sob pedidos paralelos | `ConcurrencyTests`, `LedgerTests` | Todo commit |
| Contrato | O SDK oficial da Anthropic funciona contra o Gateway em `/v1/messages` e `/v1/models`, sem streaming | `SdkMessagesTests`, `SdkModelsTests`, `SdkErrorsTests` | Todo commit, sem chave |
| Arquitetura | `Core` sem referência a provedor, EF Core ou Npgsql; Gateway sem estado em memória; adaptadores sem referência entre si; nada de `src/` depende do runner dos evals; toda tabela com `tenant_id` e RLS forçado (esta no `IntegrationTests`, contra o Postgres); versão do SDK fixa; observabilidade e serviço `evals` no Compose | `Orbita.Architecture.Tests` | Todo commit |
| Evals | Qualidade: resumo do Office sem invenção, reidentificação de CPF e e-mail, review do Dev, suficiência do modelo econômico, admissão de desconhecimento e formato pedido | `evals/` | Sob demanda, com chave |

**Por que Postgres real.** Os testes de integração rodam contra o Postgres do Compose, e não contra InMemory ou SQLite, porque estes não reproduzem o bloqueio de linha (`FOR UPDATE`) nem o RLS, que são o que se quer provar.

**Como rodar** (só com Docker): `docker compose --profile tests run --rm --build tests`. Fora do Docker: `docker compose up -d postgres migrate` e depois `dotnet test Orbita.sln`. O comando completo leva cerca de 10 minutos.

**Evidência da última execução (18/12/2026).** `docker compose --profile tests run --rm --build tests` terminou com **750 testes executados, nenhum com falha**: 28 de arquitetura, 380 unitários e 342 de integração (resumo do executor; o serviço `tests` não recebe `ANTHROPIC_API_KEY`). A execução de 14/12 (608 testes) passava só em banco novo: dois testes de evals dependiam do gasto acumulado da equipe `Evals` no Postgres e foram isolados em um Tenant temporário (ver `AI-LOG.md`). Os evals não entram nessa contagem: rodam à parte, com chave.

**O que não é coberto, e por quê**
- **Evals:** rodados uma vez com modelos reais em 14/12/2026 (Haiku 5.5 e Sonnet 5.5, 6 casos × 3 execuções): nota média 4,94, 100% das execuções com nota 3 ou mais, nenhum caso reprovado no piso, custo de cerca de US$ 0,05 (`docs/resultados/evals-2026-12-14-3.md`). É uma amostra pequena e o juiz não é determinístico: o resultado indica, não garante, e os limites do gate são hipóteses. As duas rodadas anteriores do mesmo dia, em `docs/resultados/`, revelaram defeitos do próprio runner (limite de 30 pedidos por minuto, `max_tokens` curto e juiz sem acesso aos valores mascarados) e foram corrigidos.
- **Streaming:** o MVA recusa `stream: true`, então não há teste de fidelidade de streaming com tools.
- **Carga e desempenho:** não há teste de carga. O teste de concorrência cobre correção sob paralelismo, não vazão. Entra na Fase 3.
- **Segurança:** não há teste de intrusão. Um `azp` não falsificável só se prova com o Keycloak real (Fase 1).
- **Apresentação:** a CLI Dev tem testes de unidade e de integração. A página do Office tem testes do que o Gateway serve (arquivos, tipos, ausência de recurso externo e de armazenamento no navegador) e do fluxo de chamadas que ela faz (token `orbita-office`, resumo com PII restaurada, medidor), mas o JavaScript do navegador (DOM e validação do anexo) só tem roteiro manual: a imagem de testes não tem Node nem navegador (Fase 1).
- **Provedor real:** os testes usam o Simulated. O adaptador Anthropic tem teste de unidade, e a chamada real só roda com chave, nos evals.
