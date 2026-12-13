# Tasks

## 0. Decisões e vocabulário (preparação)

- [x] 0.1 Registrar em `docs/decisoes-mva.md` ("Roteamento") o alias `orbita-auto`, os headers `x-orbita-route-alias` e `x-orbita-route-reason`, a precedência `uso_de_tools` antes de `prompt_longo`, e atualizar o `GLOSSARY.md` (termo **Rota** com `orbita-auto`); verificar que os termos batem com as specs da change.

## 1. História 5: estimador de tokens único

- [x] 1.1 Criar `Orbita.Gateway.Core.Routing` com `RoutingOptions` (`AutoAlias`, `EconomicAlias`, `PremiumAlias`, `PromptTokenThreshold`, `CharsPerToken`), seção `Orbita:Routing` em `appsettings.json` e validação de inicialização (aliases de destino existem no Catálogo); verificar com teste unitário que alias ausente ou divisor menor que 1 impede a inicialização.
- [x] 1.2 Implementar `TokenEstimator` (caracteres do texto, incluindo `system`, ÷ divisor, arredondado para cima); verificar com testes unitários dos cenários da spec (3.000, 3.001 e 0 caracteres; divisor 4; `system` conta).

## 2. História 1: rota automática com `orbita-auto`

- [x] 2.1 Adicionar `HasTools` a `MessageRequest` e ler `tools` no `AnthropicMapper`; verificar com teste unitário do mapeador (com `tools`, `tools: []`, sem `tools`) e que `tool_use` em mensagem continua `unsupported_content`.
- [x] 2.2 Implementar `RouteDecision`, `RouteReasons` e a regra pura (`RouteRule`) com os motivos `uso_de_tools`, `prompt_longo` e `padrao`; verificar com testes unitários: 2.000 exato (econômico), 2.001 (premium), tools, tools e prompt longo juntos (motivo `uso_de_tools`) e a mesma entrada dando a mesma decisão.
- [x] 2.3 Implementar o `RouteStep` no lugar de `AliasStep` e `PlanStep`, gravando a decisão e o modelo final no `RequestContext`, e ajustar a ordem em `ServiceRegistration`; verificar com testes de integração: pedido curto e `orbita-auto` vão para o econômico (modelo recebido pelo Simulated), prompt longo e tools vão para o premium com Bruno.
- [x] 2.4 Escrever os headers `x-orbita-route-alias` e `x-orbita-route-reason` na borda e o log com `route_alias`, `route_reason` e `estimated_input_tokens`; verificar com teste de integração dos headers e de que o log não contém o texto do pedido, e de que erros antes da Rota não trazem os headers.

## 3. História 2: premium negado pelo Plano

- [x] 3.1 Implementar o fallback `premium_negado_por_plano` com o header `x-orbita-route-warning`; verificar com testes de integração: Ana com `orbita-auto` e `tools` recebe `200` pelo econômico com o aviso, e `orbita-premium` explícito continua `403 alias_not_allowed` com zero chamadas.
- [x] 3.2 Escrever o teste de mudança de Plano: Ana recebe o aviso, o Plano dela passa a incluir o premium no banco, e o mesmo pedido sem novo token vai para o premium (restaurar o Plano ao fim do teste); verificar que o teste isola o estado de banco dos demais.

## 4. História 3: alias explícito e `GET /v1/models`

- [x] 4.1 Manter o alias explícito com motivo `alias_explicito` e garantir `unknown_model` para `orbita-automatico` e nomes de provedor; verificar com testes de integração (alias permitido, alias desconhecido com zero chamadas).
- [x] 4.2 Incluir `orbita-auto` em `GET /v1/models` para todo Usuário; atualizar os testes existentes de Ana e Bruno e o teste genérico de isolamento; verificar que Ana não vê `orbita-premium` e que `401` sem token continua.

## 5. História 4: `context_too_large`

- [x] 5.1 Adicionar `CanonicalError.ContextTooLarge`, o `InputSizeStep` (depois da Rota, antes do Provedor) e o mapa de borda; verificar com testes de integração, usando catálogo de teste com `MaxInputTokens` pequeno: alias explícito acima do limite (`400`, zero chamadas), no limite exato (segue) e `orbita-auto` com premium negado caindo no econômico acima do limite.
- [x] 5.2 Rodar a suíte parametrizada com os catálogos `simulado-como-anthropic` e `simulado-como-openai` incluindo os cenários de Rota; verificar que as decisões e os códigos são os mesmos nos dois.
- [x] 5.3 Teste de ausência de estado: dois Gateways em sequência sobre o mesmo banco dão a mesma Rota e o mesmo motivo; verificar que o teste de arquitetura continua passando (`Core` sem provedor, EF Core ou Npgsql).

## 6. Fechamento

- [x] 6.1 Rodar todos os testes por Docker (`docker compose --profile tests run --rm --build tests`) e conferir que não há `.env` nem `secrets.json` no diff; verificar saída verde.
- [x] 6.2 Atualizar o `AI-LOG.md`: o que foi pedido, o que a IA gerou e o que foi corrigido (inclusive a pergunta sobre como pedir a rota automática), e registrar nele os pontos em aberto de `tools`.
