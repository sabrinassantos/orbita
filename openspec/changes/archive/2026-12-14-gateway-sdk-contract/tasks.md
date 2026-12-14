# Tasks

## 0. Decisões e preparação

- [x] 0.1 Registrar em `docs/decisoes-mva.md` as decisões novas da proposta (teste de contrato na integração, `HttpClient` do `TestServer`, divergência corrigida no Gateway, versão do SDK fixa); verificar que os termos batem com as specs e com `GLOSSARY.md`.
- [x] 0.2 Adicionar a `Orbita.Gateway.IntegrationTests` a referência ao pacote `Anthropic` `13.20.0` (mesma versão do adaptador) e confirmar que `dotnet build Orbita.sln` e o `Orbita.Architecture.Tests` seguem verdes.
- [x] 0.3 Ler `Anthropic.xml` do pacote e anotar em `design.md` os nomes das exceções tipadas por status, o acesso ao corpo do erro e os tipos de `Models.List`/`Message`; verificar que o helper previsto na decisão 3 é viável.

## 1. História 1: o SDK desserializa a mensagem do Gateway

- [x] 1.1 Criar `Support/SdkClients.cs` (`WithApiKey`, `WithAuthToken`, `AsAna`, `AsBruno`, parâmetro `maxRetries`, constante `SdkClientId` e o `HttpSpy` que guarda os headers), `Support/SdkRequests.cs` e `Support/SdkErrors.cs` (`CodeOf`, `RequestIdOf`); rodar um `Messages.Create` de reconhecimento e **listar no `design.md` toda divergência de formato** que o SDK apontar, antes de corrigir qualquer coisa.
- [x] 1.2 Teste do pedido simples pelo SDK (Ana, `orbita-economico`): `Message` completo, texto do Simulated, `StopReason` `end_turn`, `Usage` igual ao do Simulated; e do motivo `length` virando `max_tokens`; verificar com `dotnet test --filter SdkMessages`.
- [x] 1.3 Teste do `x-orbita-request-id` presente e distinto em dois pedidos feitos pelo SDK (lido da resposta bruta do SDK).
- [x] 1.4 Testes de autenticação: `ApiKey`, `AuthToken`, `client_id` fora da tabela (linha de auditoria com Frente nula) e SDK sem credencial válida recebendo `401` com `error.code`; verificar que os headers `x-stainless-*` e `anthropic-version` não alteram o resultado.
- [x] 1.5 Se a tarefa 1.1 listou divergências: para cada uma, rodar `/openspec-update-change` (delta em `gateway-messages` ou `model-catalog`), corrigir `AnthropicMapper`/`AnthropicEndpoints` e ver o teste passar; se nenhuma, registrar "nenhuma divergência" no `AI-LOG.md`.

## 2. História 2: o SDK lista só os modelos do Plano

- [x] 2.1 Teste de `Models.List` para Ana (`orbita-auto`, `orbita-economico`) e Bruno (também `orbita-premium`), conferindo `Id`, `DisplayName` e `CreatedAt` preenchidos em cada item.
- [x] 2.2 Teste de isolamento: mudar o Plano de um Usuário de teste no banco e ver o SDK dele refletir a mudança sem novo token, e a lista do outro Tenant não se alterar; restaurar o Plano ao fim.

## 3. História 3: erros e streaming legíveis pelo SDK

- [x] 3.1 Testes de erro por código: `unknown_model` (`400`), `alias_not_allowed` (`403`), `budget_exceeded` (`429`), `provider_timeout` (`504`) e `unsupported_content` (`400`, bloco de imagem), cada um com a exceção do status certo, `error.code` e `request_id` legíveis e zero chamadas ao Simulated nos casos de bloqueio.
- [x] 3.2 Teste de `Messages.CreateStreaming` recebendo `400 streaming_not_supported` como exceção, sem falha de parse e sem chamada ao Simulated.
- [x] 3.3 Teste do retry padrão do SDK: `400` e `403` geram uma só linha de auditoria por pedido (sem repetição).

## 4. História 4: o teste falha quando o contrato quebra

- [x] 4.1 Teste de versão, em `Orbita.Architecture.Tests` (regra entre projetos, sem Gateway nem banco): a versão do pacote `Anthropic` do projeto de testes é igual à do adaptador (lendo os dois `.csproj`), com mensagem que explica por quê.
- [x] 4.2 Provocar uma quebra de propósito (renomear `display_name` no endpoint, localmente) e ver o teste de `Models.List` falhar com mensagem que aponta o campo; reverter. Registrar no `AI-LOG.md`.
- [x] 4.3 Rodar `docker compose --profile tests run --rm --build tests` com tudo e ver verde, sem `ANTHROPIC_API_KEY` no ambiente.

## 5. Fechamento

- [x] 5.1 Atualizar `docs/decisoes-mva.md` se algo mudou durante a implementação e `AGENTS.md` (seção Comandos) se o comando de teste mudou.
- [x] 5.2 Atualizar o `AI-LOG.md`: o que foi pedido, o que a IA gerou, o que foi corrigido (inclusive o que o SDK revelou e erros da IA).
