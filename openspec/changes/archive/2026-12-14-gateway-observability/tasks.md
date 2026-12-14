# Tasks

## 0. Decisões e preparação

- [x] 0.1 Registrar em `docs/decisoes-mva.md` as decisões novas da proposta (instrumentos no `Core`, exportador condicional, métricas gravadas depois do fechamento, custo mesmo sem auditoria, `status` como rótulo e `error_code` fora, `sem_equipe`, sem contador de acessos negados); conferir que os termos batem com as specs e com `GLOSSARY.md`.
- [x] 0.2 Adicionar à `Orbita.Gateway.Api` os pacotes `OpenTelemetry.Extensions.Hosting`, `OpenTelemetry.Instrumentation.AspNetCore` e `OpenTelemetry.Exporter.OpenTelemetryProtocol` (versões conferidas na hora); rodar `dotnet build Orbita.sln`.
- [x] 0.3 Em `Orbita.Architecture.Tests`, incluir `OpenTelemetry` na lista de proibidos do `Core` e ver o teste continuar verde (requisito "Métricas": `Core` só com a BCL).

## 1. História 1: custo, tokens e latência por Tenant, Equipe e Frente

- [x] 1.1 Criar `Core/Telemetry/OrbitaTelemetry.cs` com `Meter` e `ActivitySource` `Orbita.Gateway`, os seis instrumentos da tabela do `design.md` e o método de registro de Pedido (rótulos, `sem_frente`, `sem_equipe`, `decimal` para `double`).
- [x] 1.2 Chamar o registro em `MessagePipeline.RunAsync` e `CloseFailedAsync`, depois do `closer.CloseAsync`, com a duração calculada pelo `TimeProvider`.
- [x] 1.3 Testes unitários das métricas com `MeterListener`: Pedido `ok` (contagem, tokens de entrada e saída, custo, rótulos), sem Frente, bloqueado sem tokens nem custo, `user_not_provisioned` com `sem_equipe`, custo registrado com `AuditNotRecorded`; verificar com `dotnet test --filter OrbitaTelemetry`.
- [x] 1.4 Testes unitários de cardinalidade: `user_id` só no custo, `request_id` em nenhuma métrica, o conjunto de rótulos de cada instrumento igual ao documentado, `error_code` fora das métricas.
- [x] 1.5 Testes unitários da latência: medição em `ok`, em erro do Provedor (`504`), em bloqueio e em cancelamento, com `FakeTimeProvider`.
- [x] 1.6 Teste de integração de isolamento (`GatewayFactory`): Pedidos de Ana (`vertice`) e Bruno (`acme`) geram medições separadas, cada uma só com o `tenant_id` do autor.

## 2. História 2: trace do Pedido sem conteúdo

- [x] 2.1 Abrir o span `orbita.request` no `MessagePipeline` com os atributos do `design.md` e marcar erro com o `error_code`; abrir `orbita.provider_call` no `ProviderCallStep` e `orbita.close` no `RequestCloser`.
- [x] 2.2 Testes unitários com `ActivityListener`: Pedido `ok` com os três spans e os atributos; recusa `alias_not_allowed` com erro marcado e sem span do Provedor; erro do Provedor (`502`) com só o código canônico, sem a mensagem.
- [x] 2.3 Configurar na `Api` (`Program.cs` ou método de extensão em arquivo próprio) o SDK: fontes e medidores `Orbita.Gateway`, instrumentação do ASP.NET Core sem exceção nem corpo, logs por OTLP com mensagem formatada; sem instrumentação do HTTP do Provedor nem do Npgsql.
- [x] 2.4 Teste de integração do pai do span: o `orbita.request` é filho do span HTTP do ASP.NET Core, no mesmo trace.
- [x] 2.5 Teste de integração "sem conteúdo": Pedido com CPF, e-mail e chave de API sintéticos (formato válido, domínio `example.com`); percorrer métricas, atributos e eventos de spans e logs capturados e afirmar que nenhum contém o CPF, o e-mail, a chave, o prompt, a resposta nem o token do cliente.

## 3. História 3: contador de contingência da auditoria

- [x] 3.1 Chamar o registro da contingência em `LogAuditContingencyReporter.Report`, mantendo o log crítico igual; atualizar o comentário da classe (o alerta agora existe como contador).
- [x] 3.2 Teste do contador de contingência: uma medição com só o `tenant_id` (unitário, sobre `OrbitaTelemetry`) e o log `audit_contingency` mantido (integração, em 3.3). O reporter é `internal` na `Api`, então não ganha teste unitário próprio.
- [x] 3.3 Teste de integração com o `AuditFailureInterceptor`: falha persistente em Pedido `200` sobe o contador e devolve a resposta original; Pedido bloqueado com auditoria indisponível devolve `503 audit_unavailable` e não sobe o contador.

## 4. História 5: painel no compose

- [x] 4.1 Conferir na documentação oficial do Aspire Dashboard a imagem e a tag, a variável de acesso anônimo, as portas e o protocolo OTLP; registrado na decisão 8 do `design.md` (`mcr.microsoft.com/aspire/dashboard:17.0.1`, `ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true`, OTLP gRPC 18889 interno).
- [x] 4.2 Adicionar o serviço `aspire-dashboard` em `infra/docker-compose.yml` (imagem `mcr.microsoft.com/aspire/dashboard:17.0.1`, `ASPIRE_DASHBOARD_UNSECURED_ALLOW_ANONYMOUS=true`, `127.0.0.1:${DASHBOARD_PORT:-18888}:18888`, sem publicar 18889 nem 18890) e as variáveis `OTEL_EXPORTER_OTLP_ENDPOINT` e `OTEL_SERVICE_NAME` no `gateway`, sem `depends_on` do painel; documentar `DASHBOARD_PORT` no `.env.example`.
- [x] 4.3 Ligar o exportador OTLP em `Program.cs` só quando `OTEL_EXPORTER_OTLP_ENDPOINT` existir; teste de integração com o destino apontando para um endereço que não responde: o Pedido é atendido e o `/health/ready` segue `200`.
- [x] 4.4 Teste de arquitetura sobre `infra/docker-compose.yml` (lê o YAML, sem Docker): portas do painel com `127.0.0.1`, porta OTLP não publicada, `gateway` sem `depends_on` do painel.
- [x] 4.5 Subir `docker compose up --build`, enviar Pedidos de Ana e Bruno por `/dev/token`, abrir o painel e ver custo, tokens, latência, traces e logs correlacionados; anotar no `AI-LOG.md` o que apareceu e qualquer ajuste.

## 5. História 4: retries do cliente

- [x] 5.1 Ler `x-stainless-retry-count` em `/v1/messages` depois do `Caller` e chamar `RecordClientRetry(frente)` só se for inteiro maior que 0.
- [x] 5.2 Testes unitários do leitor do header (`2`, `0`, ausente, `abc`, `-1`, número enorme) e da métrica (rótulo `frente`, sem `user_id`).
- [x] 5.3 Teste de integração: Pedido com `x-stainless-retry-count: 2` sobe o contador com a Frente; `0`, ausente e `abc` não mudam o contador e os Pedidos são atendidos.

## 6. Fechamento

- [x] 6.1 Rodar `docker compose --profile tests run --rm --build tests` com tudo e ver verde, sem `ANTHROPIC_API_KEY` e sem painel.
- [x] 6.2 Atualizar `AGENTS.md` (seção Comandos) com o endereço do painel e a variável `DASHBOARD_PORT` (o `README.md` ainda não existe); e `docs/decisoes-mva.md` se algo mudou durante a implementação.
- [x] 6.3 Atualizar o `AI-LOG.md`: o que foi pedido, o que a IA gerou, o que foi corrigido (inclusive erros da IA e o que o painel revelou).
