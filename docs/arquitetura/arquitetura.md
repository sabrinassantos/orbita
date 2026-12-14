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
| Avaliação de qualidade | Cerca de 10 casos com juiz LLM, rubrica e nota de 1 a 5, sob demanda, passando pelo Gateway numa equipe `evals` | `decisoes-mva.md` |

### Específico de cada Frente

| Frente | O que é só dela |
|---|---|
| Office | Página estática (`web/office/`): anexo de `.txt`, `.md` e `.csv` até 200 KB, seletor de usuário de teste, medidor de consumo |
| Dev | CLI .NET (`agents/`): `orbita review`, contexto de arquivos do repositório, Agente definido por um arquivo de instruções e alias de modelo |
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
- **Frente falsificável:** o `/dev/token` aceita qualquer `client_id`. A garantia de que o `azp` não é falsificável vale com o Keycloak.
- **Papel no token:** `role` (`member`, `tenant_admin`) vai no token, então revogar um admin só vale quando o token expira (até 8 horas no emissor de dev).
- **Auditoria:** imutável para a aplicação, não à prova de adulteração por quem administra o banco. Falha ao gravar a auditoria: o pedido bloqueado falha com `503 audit_unavailable` (falha fechada); o pedido que já chamou o Provedor tem uma segunda tentativa e, se persistir, devolve a resposta (ou o erro original do Provedor), a Reserva vence sozinha, o registro de contingência vai para o log (só metadados) e o custo desse pedido fica sem registro na trilha.
- **Rate limit:** sob concorrência pesada a contagem pode passar do limite por uma pequena folga.
- **Mascaramento:** por formato (CPF por extenso, com espaços ou quebrado em linhas não é detectado); no streaming só vai a máscara de ida, sem restauração na volta.
- **Idempotência:** ausente; um cliente que repete o pedido por timeout é cobrado duas vezes.
- **LGPD:** só os controles técnicos (mascaramento, auditoria sem conteúdo, isolamento). RIPD, base legal, política de retenção e contrato com o provedor ficam para a Fase 1, e a API da Anthropic é transferência internacional de dados.
- **Administração do Tenant:** a API de administração (`gateway-admin`) e a criação de usuários ficam fora do MVA; o seed cria os Tenants `vertice` e `acme`, a Ana e o Bruno.
- **Preços do catálogo:** valores reais precisam ser confirmados na página oficial de preços antes da demonstração; com preço zero o orçamento nunca bloqueia.

## 5. Estratégia de testes

Testes e evals respondem a perguntas diferentes. **Testes** provam comportamento determinístico, rodam a cada commit contra o adaptador Simulated, sem chave e sem custo. **Evals** medem a qualidade das respostas com um modelo juiz, rodam sob demanda e exigem a chave real da Anthropic.

| Tipo | O que prova | Projeto | Quando roda |
|---|---|---|---|
| Unitário | Regras isoladas: Mascaramento, rota, estimador de tokens, política de orçamento, catálogo e custo, resiliência frente ao provedor, erros canônicos | `Orbita.Gateway.UnitTests` | Todo commit |
| Integração | Colaboração real com Postgres: RLS, Reserva e Liquidação, auditoria imutável, autenticação, pipeline completo, feature flags, telemetria | `Orbita.Gateway.IntegrationTests` | Todo commit, no Docker |
| Isolamento entre Tenants | Um usuário nunca recebe dado de outro, em API e em banco | `IsolationTests`, `RlsTests` | Todo commit |
| Concorrência | Reserva atômica e limites de vazão sob pedidos paralelos | `ConcurrencyTests`, `LedgerTests` | Todo commit |
| Contrato | O SDK oficial da Anthropic funciona contra o Gateway em `/v1/messages` e `/v1/models`, sem streaming | `SdkMessagesTests`, `SdkModelsTests`, `SdkErrorsTests` | Todo commit, sem chave |
| Arquitetura | `Core` sem referência a provedor, EF Core ou Npgsql; versão do SDK fixa; observabilidade no Compose | `Orbita.Architecture.Tests` | Todo commit |
| Evals | Qualidade: resumo do Office, reidentificação de CPF e e-mail, review do Dev, suficiência do modelo econômico | `evals/` | Sob demanda, com chave |

**Por que Postgres real.** Os testes de integração rodam contra o Postgres do Compose, e não contra InMemory ou SQLite, porque estes não reproduzem o bloqueio de linha (`FOR UPDATE`) nem o RLS, que são o que se quer provar.

**Como rodar** (só com Docker): `docker compose --profile tests run --rm --build tests`. Fora do Docker: `docker compose up -d postgres migrate` e depois `dotnet test Orbita.sln`. O comando completo leva cerca de 10 minutos.

**Evidência da última execução (14/12/2026).** O comando acima terminou com código de saída 0, sem teste com falha. O código tem 399 métodos de teste (`[Fact]` e `[Theory]`): 156 unitários, 237 de integração e 6 de arquitetura. Cada `[Theory]` roda mais de um caso, então o total executado é maior. Não registrei a linha de resumo do executor, por isso não cito o total executado.

**O que não é coberto, e por quê**
- **Evals:** a pasta `evals/` ainda não tem casos nem resultados (change `quality-evals`). Até lá, a qualidade das respostas não está medida.
- **Streaming:** o MVA recusa `stream: true`, então não há teste de fidelidade de streaming com tools.
- **Carga e desempenho:** não há teste de carga. O teste de concorrência cobre correção sob paralelismo, não vazão. Entra na Fase 3.
- **Segurança:** não há teste de intrusão. Um `azp` não falsificável só se prova com o Keycloak real (Fase 1).
- **Apresentação:** os protótipos Office e Dev ainda não têm teste automatizado (changes `proto-office-web` e `proto-dev-cli`).
- **Provedor real:** os testes usam o Simulated. O adaptador Anthropic tem teste de unidade, e a chamada real só roda com chave, nos evals.
