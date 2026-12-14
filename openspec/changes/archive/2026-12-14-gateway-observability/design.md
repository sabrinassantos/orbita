# Design

## Context

O pipeline (`MessagePipeline`) roda os passos e entrega o desfecho ao `RequestCloser`, que liquida ou libera a Reserva e grava a auditoria. Tudo o que a telemetria precisa já está no `RequestContext` no fim do Pedido: Tenant, Equipe (`User.Team`), `sub`, Frente, alias, Rota, tokens (`Usage`), custo e o erro canônico. O log `pedido ...` (`RequestLog`) já usa esses campos, e o `LogAuditContingencyReporter` (Api) grava o log crítico `audit_contingency`, deixado para esta change ligar a um contador. Hoje não há OpenTelemetry no código. O compose (`infra/docker-compose.yml`) tem `postgres`, `migrate`, `gateway` e `tests`. Motivação em `proposal.md`.

Restrições: `Orbita.Gateway.Core` só com a BCL e `Microsoft.Extensions.*.Abstractions` (teste de arquitetura); gateway sem estado; conteúdo nunca em log nem trace; rótulos limitados (`docs/decisoes-mva.md`, "Preparação para escalar"); cada teste no projeto certo (`AGENTS.md`).

## Goals / Non-Goals

**Goals:** custo, tokens, latência, Pedidos, retries e contingência como métricas; um trace por Pedido; painel no compose; garantia testada de que nada de conteúdo vaza e de que a cardinalidade está dentro do combinado.

**Non-Goals:** Grafana, alertas, retenção, contador de acessos negados, instrumentação automática do HTTP do Provedor e do Npgsql, medir o Office.

## Decisions

### 1. Instrumentos no `Core`, SDK na `Api`

`System.Diagnostics.Metrics.Meter` e `System.Diagnostics.ActivitySource` fazem parte do `System.Diagnostics.DiagnosticSource`, incluído no framework (net10.0). Uma classe estática `OrbitaTelemetry` no `Core` (pasta `Telemetry/`) cria o `Meter` e o `ActivitySource` com o nome `Orbita.Gateway` e expõe métodos de registro (`RecordRequest`, `RecordClientRetry`, `RecordAuditContingency`, `StartRequestActivity`). A `Api` referencia `OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Instrumentation.AspNetCore` e `OpenTelemetry.Exporter.OpenTelemetryProtocol`, e registra `AddSource("Orbita.Gateway")` e `AddMeter("Orbita.Gateway")`.

**Alternativa:** uma porta `ITelemetry` no `Core` com adaptador na `Api`. Mais código sem ganho: `Meter` e `ActivitySource` já são a abstração padrão do .NET e, sem listener, custam quase nada; os testes leem com `MeterListener` e `ActivityListener`, sem mock.

O teste de arquitetura passa a incluir `OpenTelemetry` na lista de proibidos do `Core` (referência e dependência de tipo).

### 2. As métricas são gravadas no fim do Pedido

`MessagePipeline.RunAsync` e `CloseFailedAsync` chamam `OrbitaTelemetry.RecordRequest(context, finalError, elapsed)` **depois** do `closer.CloseAsync`, que pode trocar o erro por `audit_unavailable`. O status é o da auditoria (`AuditOutcome.Status(finalError)`). A duração vem de `TimeProvider` (`ReceivedAt` até o fim), não de `Stopwatch` solto, para o teste controlar o relógio.

| Instrumento | Tipo | Rótulos |
|---|---|---|
| `orbita.gateway.requests` | contador | `tenant_id`, `team_id`, `frente`, `status` |
| `orbita.gateway.request.duration` (s) | histograma | `tenant_id`, `team_id`, `frente`, `status` |
| `orbita.gateway.tokens` | contador | `tenant_id`, `team_id`, `frente`, `direction` (`input`/`output`) |
| `orbita.gateway.cost` (USD) | contador (`double`) | `tenant_id`, `team_id`, `frente`, `user_id` |
| `orbita.gateway.client_retries` | contador | `frente` |
| `orbita.gateway.audit_contingency` | contador | `tenant_id` |

Custo e tokens só são registrados quando existem (Pedido `ok` para o custo; tokens quando `Usage` não é nulo). Um Pedido `bloqueado` não gera nenhum dos dois. O custo é registrado também quando `AuditNotRecorded` é verdadeiro: a métrica mede o que o Provedor cobrou; o contador de contingência sinaliza que o Orçamento não o refletiu. O `decimal` do custo vira `double` só na métrica.

`team_id` ausente vira `sem_equipe` e `frente` nula vira `sem_frente` (já é o vocabulário do `GLOSSARY.md`). Pedidos que falham antes de existir Tenant (`401`) não passam pelo pipeline e não geram métrica de Pedido.

### 3. Retries lidos na `Api`

O `Core` não conhece o nome do header HTTP. O endpoint `/v1/messages` passa o valor de `x-stainless-retry-count`, logo depois de obter o `Caller` (Frente conhecida), a `OrbitaTelemetry.RecordClientRetry(valor, frente)`, que decide se conta: só dígitos decimais (`NumberStyles.None`, sem sinal nem espaço) de valor maior que 0. Valor inválido é ignorado em silêncio (o header é do cliente e não pode mudar o resultado). Pedidos que falham na autenticação não contam, porque não têm Frente.

### 4. Contingência no reporter existente

`LogAuditContingencyReporter.Report` chama `OrbitaTelemetry.RecordAuditContingency(r.TenantId)` além do log crítico, que não muda. O reporter só é chamado no ramo de contingência do `RequestCloser` (tentativas esgotadas com o Provedor já chamado), então o `503 audit_unavailable` do bloqueado fica de fora sem lógica extra.

### 5. Trace: um span do Pedido e dois filhos

`MessagePipeline.RunAsync` abre `orbita.request` (kind `Internal`, filho do span do ASP.NET Core pelo `Activity.Current`) e o fecha depois do fechamento do Pedido. `ProviderCallStep` abre `orbita.provider_call` (atributos `provider` e `model`, o modelo no Provedor) e o `RequestCloser` abre `orbita.close` (atributo `outcome`: `settle`, `release` ou `audit_only`). Atributos do span do Pedido: `orbita.request_id`, `orbita.tenant_id`, `orbita.team_id`, `orbita.user_id`, `orbita.frente`, `orbita.alias_requested`, `orbita.alias_resolved`, `orbita.route_reason`, `orbita.status`, `orbita.error_code`. Erro: `Activity.SetStatus(Error)` com o `error_code` como descrição (nunca a mensagem). Sem listener, `StartActivity` devolve `null` e nada é alocado.

**O que não entra:** `AddHttpClientInstrumentation` e Npgsql ficam desligados (poderiam expor URL do Provedor e SQL com parâmetros). A instrumentação do ASP.NET Core é ligada com `RecordException = false`, e o enriquecimento padrão não captura corpo nem headers de autorização (confirmado por teste).

### 5b. O campo `model` é texto livre do cliente

O alias pedido só vai para o span (`orbita.alias_requested`) e para o log `pedido` depois de reconhecido: o `RouteStep` grava `RequestContext.RequestedAlias` quando o `model` é `orbita-auto` ou um alias do Catálogo. Qualquer outro valor, ou um Pedido que caiu antes da Rota, aparece como `desconhecido`. Antes, o span e o log (`alias=`) levavam o texto cru do campo, que pode ter conteúdo. O erro `unknown_model` devolvido ao próprio cliente não muda.

### 5c. `status` e o `400`

O rótulo `status` é o da auditoria (`AuditOutcome.Status`), decisão de `docs/decisoes-mva.md`: `bloqueado` é todo `400`, `403` e `429` que não seja do Provedor, inclusive `400 invalid_request`. O nome pode sugerir um bloqueio por regra, mas mudá-lo faria a métrica divergir da trilha; quem precisa separar usa o `error_code` do trace e do log, não da métrica.

### 6. Logs e correlação

O provedor de logs do OpenTelemetry envia os logs existentes por OTLP, com `TraceId`/`SpanId` do `Activity.Current` (automático). Os logs já levam `request_id`, `tenant_id`, `team_id` e `user_id`. `IncludeScopes` fica desligado e `IncludeFormattedMessage` ligado, para o painel mostrar a mensagem. Nenhum log novo é criado; o teste de "sem conteúdo" percorre os logs capturados.

### 7. Exportação condicional e sem dependência do painel

`Program.cs` só chama `UseOtlpExporter()` se `OTEL_EXPORTER_OTLP_ENDPOINT` estiver definida (lida pela configuração, então vale variável de ambiente). A exportação do SDK é em lote e assíncrona: indisponibilidade do destino descarta o lote e escreve um aviso interno do SDK, sem tocar no Pedido. O `/health/ready` não consulta o painel.

### 8. Aspire Dashboard no compose

Serviço `aspire-dashboard` com a imagem `mcr.microsoft.com/aspire/dashboard:17.0.1` (caminho oficial atual; `mcr.microsoft.com/dotnet/aspire-dashboard` é o legado; tag fixa, nunca `latest`), variável `ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true` (atalho que põe em `Unsecured` a interface, o OTLP e a API), porta da interface `127.0.0.1:${DASHBOARD_PORT:-18888}:18888` e **sem** publicar as portas OTLP (o Gateway usa a rede interna do compose: `OTEL_EXPORTER_OTLP_ENDPOINT=http://aspire-dashboard:18889` com `OTEL_EXPORTER_OTLP_PROTOCOL=grpc`; a porta 18890 é o OTLP/HTTP, alternativa se o gRPC sem TLS der problema). Conferido em 14/12/2026 em aspire.dev (`/dashboard/standalone/`) e no README do dotnet-docker. Nesse modo a ingestão OTLP é sem autenticação, por isso nenhuma porta OTLP sai da rede do compose. O `gateway` não declara `depends_on` do painel. O painel guarda em memória: reiniciar apaga.

**Alternativa:** publicar a porta OTLP para enviar de fora do compose. Rejeitada: aumenta a superfície sem necessidade, e o painel é anônimo.

### 9. Testes

- **`Orbita.Gateway.UnitTests`** (sem host nem banco): `OrbitaTelemetry` com `MeterListener` e `ActivityListener` e o `MessagePipeline` de `TestPipelines.cs` com o Simulated: rótulos de cada instrumento, `sem_frente`/`sem_equipe`, custo só no `ok`, tokens só com uso, `user_id` só no custo, `request_id` em nenhuma métrica, histograma em erro e cancelamento, spans e atributos, erro marcado com o código, parser do header de retry e contador de contingência pelo reporter.
- **`Orbita.Gateway.IntegrationTests`** (usa `GatewayFactory`): Ana e Bruno com Pedidos e métricas separadas por Tenant (isolamento); header de retry no endpoint; contingência de verdade com o `AuditFailureInterceptor` (sobe o contador; o `503` do bloqueado não); Pedido com CPF, e-mail e chave sintéticos sem aparecer em nenhum rótulo, atributo ou log capturado; Gateway com destino OTLP inexistente atendendo normalmente.
- **`Orbita.Architecture.Tests`:** `Core` sem `OpenTelemetry`; verificação do compose (portas do painel com `127.0.0.1`, porta OTLP não publicada, `gateway` sem `depends_on` do painel) lendo o YAML, sem Docker.

## Risks / Trade-offs

- **O painel anônimo é uma superfície de dados** → só `127.0.0.1`, só dados sintéticos, nenhum conteúdo de prompt; a spec e o teste de compose fixam isso.
- **O custo em métrica diverge do gasto do Orçamento na contingência** → intencional e sinalizado pelo contador; documentado em "Decisões novas".
- **Nome de variável e imagem do Aspire Dashboard mudam entre versões** → conferir na documentação ao montar o compose e fixar a versão; o teste do compose cobre só o que importa (portas e dependência).
- **Cardinalidade com `user_id` no custo** → poucos usuários de teste no MVA; o teste fixa o conjunto de rótulos para uma mudança futura ser consciente. Na Fase 1, sai das métricas se as séries crescerem.
- **Amostragem de traces** → o log e a métrica são os registros confiáveis (decisão em "Isolamento entre tenants"); o MVA exporta todos os traces.
- **`Activity.Current` perdido em `Task` sem contexto** → o pipeline é `async` linear, sem threads soltas; o teste de integração confere o pai do span.

## Migration Plan

Sem migração de banco. O compose ganha um serviço e variáveis; quem já tem `.env` não precisa mudar nada (`DASHBOARD_PORT` é opcional). Rollback: remover o serviço, as variáveis `OTEL_*` e a chamada em `Program.cs`; as chamadas em `OrbitaTelemetry` ficam inertes sem listener.

## Open Questions

- Nenhuma de pesquisa: imagem, tag, variável anônima e portas foram conferidas (decisão 8). Fica só a confirmação em execução: o exportador gRPC sem TLS chegando ao painel (tarefa 4.5); se falhar, trocar para `http://aspire-dashboard:18890` com `OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf`, sem mudar código.
