# Proposal

## Why

Hoje a observabilidade do Gateway é só log estruturado. O desafio pede visibilidade de custo, tokens e latência por Tenant, Equipe e Frente, e a decisão de 13/12 pôs a telemetria de volta no MVA: ela deixa a operação visível na demonstração. Duas changes anteriores deixaram o terreno pronto e prometeram esta: a Frente já está no contexto do Pedido (`gateway-core-tenancy`), e o log crítico `audit_contingency` (`gateway-audit-pii`) espera um contador e um alerta de verdade. Esta change (4c de 8) liga traces e métricas OpenTelemetry ao pipeline e sobe um Aspire Dashboard no `docker compose` para mostrá-los.

## What Changes

- **Instrumentação no `Orbita.Gateway.Core`, só com a BCL.** Uma classe de telemetria (`ActivitySource` e `Meter` de `System.Diagnostics`, que fazem parte do .NET) registra os traces e as métricas no pipeline. O `Core` não ganha pacote nenhum; o teste de arquitetura passa a proibir também `OpenTelemetry` no `Core`.
- **Pacotes e exportação na `Orbita.Gateway.Api`.** `OpenTelemetry.Extensions.Hosting`, instrumentação do ASP.NET Core e exportador OTLP, ligados no `Program`. O destino vem de `OTEL_EXPORTER_OTLP_ENDPOINT`; sem a variável, nada é exportado (testes e execução sem painel funcionam igual). Trocar o painel é trocar o endereço.
- **Métricas** (rótulos `tenant_id`, `team_id` e `frente`, com `sem_frente` e `sem_equipe` para ausentes):
  - custo em USD (com `user_id` só nesta), tokens de entrada e de saída, contagem de Pedidos por status (`ok`, `bloqueado`, `erro`) e latência do Pedido;
  - Pedidos com `x-stainless-retry-count` maior que 0 (rótulo `frente`, sem `user_id`): evidência para o gatilho da idempotência na Fase 1;
  - contador de contingência da auditoria, incrementado junto com o log `audit_contingency`: é o alerta de que a Liquidação e a linha de auditoria falharam juntas.
- **Traces:** um span por Pedido no pipeline (filho do span do ASP.NET Core) com atributos de metadados (`request_id`, `tenant_id`, `team_id`, `user_id`, `frente`, alias, motivo da Rota, status, `error_code`) e spans filhos da chamada ao Provedor e do fechamento (Liquidação ou liberação mais auditoria). Nunca corpo de requisição ou resposta.
- **Logs:** os logs estruturados existentes passam a seguir o mesmo caminho OTLP, correlacionados ao trace. Nada novo é logado.
- **Compose:** serviço `aspire-dashboard` com acesso anônimo e a porta da interface publicada só em `127.0.0.1`; o Gateway recebe `OTEL_EXPORTER_OTLP_ENDPOINT` apontando para ele. O Gateway não depende do painel: se ele cair, os Pedidos seguem.
- **Documentação:** `docs/decisoes-mva.md` (decisões novas abaixo), `README.md`/`AGENTS.md` com o endereço do painel, e o `AI-LOG.md` ao fim.

## Decisões de `docs/decisoes-mva.md` que a change implementa

- "Preparação para escalar": OpenTelemetry com traces e métricas de custo, tokens e latência por tenant; logs estruturados com `request_id`, `tenant_id`, `team_id` e `user_id`; 12-factor.
- **Aspire Dashboard** no `docker compose`, anônimo e com porta só em `127.0.0.1` (decisão de 13/12), recebendo OTLP; trocar o painel é mudar o endpoint.
- **Rótulos de métrica:** `tenant_id`, `team_id` e `frente` nas métricas de custo e tokens; `user_id` só na de custo; `request_id` nunca em métrica; sem captura de corpo de requisição ou resposta.
- **Métrica de retries do cliente** (`x-stainless-retry-count` > 0, rótulo `frente`, sem `user_id`), só para clientes que usam o SDK.
- "Auditoria", contingência: "o alerta real vem na `gateway-observability`" (contador ligado ao log `audit_contingency`).
- Ordem das changes: 4c, depois da 4b; `Core` só com a BCL e pacotes só na `Api`.

**Decisões novas desta change (a registrar em `docs/decisoes-mva.md` ao aplicar):**

| Decisão | Por quê |
|---|---|
| Os instrumentos (`Meter`, `ActivitySource`) ficam no `Core`; o SDK do OpenTelemetry e o exportador, só na `Api` | `System.Diagnostics.Metrics` e `ActivitySource` são da BCL, então o `Core` instrumenta sem referenciar pacote, e o teste de arquitetura garante. Quem escolhe o destino é a `Api`. |
| Sem `OTEL_EXPORTER_OTLP_ENDPOINT`, nenhum exportador é registrado | Testes e execução sem o painel não tentam conexão nem poluem o log de erros. |
| As métricas são gravadas no fim do Pedido, depois do fechamento (`RequestCloser`) | O status final (inclusive `503 audit_unavailable`) só é conhecido ali; evita contar um Pedido como `ok` e depois trocá-lo. |
| O custo é medido mesmo quando a linha de auditoria não gravou | A métrica é independente do Orçamento: o Provedor cobrou. É justamente o caso do contador de contingência, que sinaliza a diferença entre a métrica e o gasto no Orçamento. |
| `status` (`ok`, `bloqueado`, `erro`) entra como rótulo de Pedidos e latência; `error_code` fica só no trace e no log | O status tem 3 valores; o código tem dezenas e já está na auditoria. Mantém a cardinalidade baixa. |
| Equipe ausente (Pedido recusado antes de resolver o Usuário) usa o rótulo `sem_equipe` | Evita série sem rótulo e mantém o Tenant sempre presente. |
| Contador de acessos negados por motivo (`cross_tenant_access`/`not_found`) **não** entra | Nenhum endpoint busca por identificador no MVA (decisão em "Isolamento entre tenants"); entra com o primeiro que exigir. |

## Fora de escopo e por quê

| Item | Por quê |
|---|---|
| Grafana, persistência, retenção, alertas e login | Fase 1 do roadmap. O Aspire Dashboard guarda tudo em memória, não tem alertas e mostra todos os Tenants juntos (visão de operação, só com dados sintéticos). O contador de contingência fica pronto para o alerta futuro. |
| Alertas reais (regra, notificação) | O Aspire Dashboard não alerta. Aqui entram só as métricas que os alertas vão consumir. |
| Contador de acessos negados e log do motivo real | Sem endpoint por identificador no MVA (ver acima). |
| `user_id` em outras métricas, `request_id` em métrica | Decisão fechada: cardinalidade. O consumo por usuário migra para a trilha de auditoria na Fase 1. |
| Captura de corpo, prompt, resposta ou headers de autorização | O conteúdo nunca entra em log ou trace. |
| Instrumentação do cliente HTTP do Provedor e do Npgsql | O span do Provedor é feito à mão, com metadados. Instrumentação automática poderia expor URL e SQL; fica para a Fase 1 com revisão. |
| Medir retries do Office (JavaScript puro) | Não envia `x-stainless-retry-count`; limite já documentado. |
| Painel de custo para gestão | Fase 1 (Grafana). O desafio não pede dashboard. |

## Histórias de usuário

1. **Como operação da Órbita, quero ver custo, tokens e latência por Tenant, Equipe e Frente no painel, para acompanhar o consumo na demonstração e identificar quem gasta mais.**
   - Um Pedido `ok` incrementa o custo, os tokens de entrada e de saída e a contagem, com `tenant_id`, `team_id` e `frente` corretos (`sem_frente` quando o `azp` não está na tabela).
   - O custo traz também `user_id`; nenhuma outra métrica o traz; nenhuma traz `request_id`.
   - A latência é registrada em cada Pedido, inclusive nos que falham.
2. **Como operação da Órbita, quero seguir um Pedido do recebimento à auditoria em um trace, correlacionado ao log pelo `request_id`, para diagnosticar uma falha sem abrir o banco.**
   - O trace mostra o Pedido, a chamada ao Provedor e o fechamento, com `request_id`, `tenant_id`, `team_id`, `user_id`, `frente`, alias, motivo da Rota, status e `error_code`.
   - Nenhum span, atributo, métrica ou log tem prompt, resposta, valor mascarado ou token de autenticação.
3. **Como operação da Órbita, quero um contador que sobe quando a auditoria não é gravada, para ser avisada de que um Pedido ficou sem linha e sem custo no gasto.**
   - Quando a contingência é registrada, o contador sobe uma vez por Pedido, com `tenant_id`, e o log `audit_contingency` continua igual.
4. **Como operação da Órbita, quero a taxa de Pedidos repetidos pelo cliente por Frente, para decidir na Fase 1 se a idempotência é urgente.**
   - Um Pedido com `x-stainless-retry-count` maior que 0 incrementa o contador com a Frente; com 0, ausente ou inválido, não.
5. **Como desenvolvedor, quero subir o painel com `docker compose up` e abri-lo no navegador, para ver a telemetria sem configurar nada.**
   - O painel responde em `127.0.0.1`, anônimo, e **não** é alcançável por outra interface da máquina.
   - Sem o painel, o Gateway sobe e atende Pedidos normalmente.

## Capabilities

### New Capabilities
- `observability`: o que o Gateway emite como telemetria (métricas, traces e logs correlacionados), com quais rótulos e atributos, o que nunca emite, o contador de contingência e a métrica de retries, e como o painel do MVA recebe tudo.

### Modified Capabilities
- Nenhuma. O `audit_contingency` continua igual; o contador é adicional. As specs `audit-trail` e `gateway-health` não mudam de comportamento.

## Impact

- **Código:** `Orbita.Gateway.Core` (classe de telemetria, chamadas em `MessagePipeline` e `ProviderCallStep`/`RequestCloser`); `Orbita.Gateway.Api` (pacotes OpenTelemetry, `Program`, leitura do header de retry, `LogAuditContingencyReporter`).
- **Pacotes novos (só na `Api`):** `OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Instrumentation.AspNetCore`, `OpenTelemetry.Exporter.OpenTelemetryProtocol`. Versões conferidas ao aplicar.
- **Testes:** unitários da classe de telemetria (rótulos, ausência de `request_id`); de integração com `MeterListener`/`ActivityListener` sobre o `GatewayFactory`; de arquitetura (`Core` sem OpenTelemetry).
- **Compose:** novo serviço `aspire-dashboard`; variáveis `OTEL_*` no `gateway`. A porta da interface vem do `.env` com padrão.
- **Configuração e banco:** nenhuma migration. Variáveis `OTEL_EXPORTER_OTLP_ENDPOINT` e `OTEL_SERVICE_NAME`.
- **Documentação:** `docs/decisoes-mva.md`, `README.md`, `AGENTS.md` (Comandos) e `AI-LOG.md`.
- **Segurança:** o painel anônimo só escuta em `127.0.0.1` e só recebe dados sintéticos; sem conteúdo de prompt em nenhum sinal.
- **Aspire Dashboard (conferido em 14/12):** imagem `mcr.microsoft.com/aspire/dashboard:17.0.1`, anônimo por `ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true`, UI 18888, OTLP gRPC 18889 e HTTP 18890 só na rede interna. Resta confirmar em execução que o gRPC sem TLS chega ao painel.
