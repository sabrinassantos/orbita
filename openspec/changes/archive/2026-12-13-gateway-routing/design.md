# Design

## Context

A change `gateway-core-tenancy` entregou o `MessagePipeline` (passos plugáveis sobre um `RequestContext`) com a sequência: usuário → streaming → validação → `AliasStep` → `PlanStep` → Provedor. Esta change troca `AliasStep` e `PlanStep` por um passo de Rota e acrescenta o estimador e o `context_too_large`, sem reabrir a estrutura. Decisões em `docs/decisoes-mva.md` ("Roteamento"); o doc não definia como o cliente pede a rota automática, e a Sabrina escolheu o alias `orbita-auto` em 13/12.

Restrições: Gateway sem estado; `Core` sem provedor, EF Core ou Npgsql; custo e estimativa sempre no núcleo; conteúdo nunca em log.

## Goals / Non-Goals

**Goals:** Rota determinística com motivo; estimador único reaproveitável pela Reserva (change 3); `context_too_large` antes de qualquer gasto; Rota visível ao cliente e disponível para a auditoria.

**Non-Goals:** Reserva e orçamento, mascaramento, auditoria, encaminhar `tools` ao Provedor, rota por Tenant ou Frente, classificador.

## Decisions

### 1. `orbita-auto` é constante do núcleo, não entrada do Catálogo
O Catálogo exige Provedor, preço e `MaxInputTokens`, e é validado na inicialização; `orbita-auto` não tem nada disso, porque sempre vira outro alias. Uma constante em `Core.Routing` evita um "alias fantasma" no Catálogo e no `allowed_aliases` do Plano (sem migration e sem mexer no seed). Todo Usuário provisionado pode usar `orbita-auto`: a restrição de Plano vale sobre o alias final, tratada pelo fallback. A validação de inicialização também recusa um Catálogo que contenha o próprio `orbita-auto`. *Alternativa:* entrada no Catálogo com `Provider: router`; recusada por exigir exceções na validação e no cálculo de custo.

### 2. Passo único `RouteStep` no lugar de `AliasStep` e `PlanStep`
Ordem do pipeline: usuário → streaming → validação → **Rota** (resolve alias, aplica Plano) → **`context_too_large`** → Provedor. O `RouteStep` produz um `RouteDecision(Alias, Reason, Warning)` no `RequestContext` e preenche `context.Model` com o alias final do Catálogo. `unknown_model` e `alias_not_allowed` continuam com os mesmos códigos. A checagem de tamanho é um passo próprio (`InputSizeStep`) logo depois, porque a change 3 insere a Reserva depois dele e a change 4 insere o mascaramento **antes** da Rota (o estimador deve ler o texto já mascarado, como diz o doc; aqui lê o texto como chega, e os tokens `[CPF_1]` mudam a conta por poucos caracteres).

### 3. Regra da Rota
```
alias == orbita-auto:
  tools?          → premium, uso_de_tools
  estimado > 2000 → premium, prompt_longo
  senão           → economico, padrao
  premium não permitido pelo Plano → economico, premium_negado_por_plano (+ warning)
alias explícito (no Catálogo): permitido → ele, alias_explicito; senão 403
```
Motivos são constantes em `RouteReasons`. `uso_de_tools` vem antes de `prompt_longo` por ser o sinal mais barato de checar e o mais forte de complexidade; é só desempate de rótulo, porque o destino é o mesmo. Em `premium_negado_por_plano` o motivo substitui o original; o sinal que causou o premium fica só no log.

Configuração (`Orbita:Routing`): `AutoAlias` (`orbita-auto`), `EconomicAlias`, `PremiumAlias`, `PromptTokenThreshold` (2000), `CharsPerToken` (3). Validação na inicialização: os dois aliases de destino existem no Catálogo, senão o Gateway falha ao subir (mesmo padrão do Catálogo).

### 4. Estimador
`TokenEstimator.Estimate(IEnumerable<ChatMessage>)`: soma dos caracteres de `TextContent` (inclui `system`, que o mapeador já converte em mensagem de sistema), dividida por `CharsPerToken`, arredondada para cima (`ceil`, em inteiro). Definição de "caractere": `string.Length` (unidades UTF-16); a diferença para pontos de código é irrelevante para uma estimativa conservadora. Definições de `tools` não entram na conta no MVA, porque não são encaminhadas. Superestimar é seguro (a Liquidação devolve a diferença, change 3).

### 5. `tools` no mapeador
O `AnthropicMapper` hoje ignora `tools`. Passa a preencher `MessageRequest.HasTools` (existe `tools` com ao menos um item). Blocos `tool_use` e `tool_result` nas mensagens continuam `unsupported_content`. Com o Simulated nada muda; o encaminhamento ao Provedor real fica fora de escopo (ver "Open Questions").

### 6. Headers e erro
`x-orbita-route-alias`, `x-orbita-route-reason` e (quando houver) `x-orbita-route-warning` são escritos pela borda a partir da `RouteDecision`; o núcleo não conhece headers. Novo `CanonicalError.ContextTooLarge(estimado, maximo)` (`400 context_too_large`); a mensagem pode trazer os números, que não são conteúdo.

### 7. Log
O log do pedido ganha `route_alias`, `route_reason` e `estimated_input_tokens`. Nada de texto.

### 8. Testes
Unitários: estimador (3.000/3.001/0, divisor 4, `system`), regra (limite 2.000 exato e 2.001, tools, precedência, premium negado). Integração com o Simulated (modelo recebido por `options.ModelId`, `Calls == 0` nos bloqueios): cenários da spec, incluindo catálogo de teste com `MaxInputTokens` pequeno, mudança de Plano sem novo token, headers e ausência de texto no log. O teste genérico de isolamento passa a cobrir `GET /v1/models` com `orbita-auto`. A suíte parametrizada pelos dois catálogos simulados roda com a mesma Rota.

## Risks / Trade-offs

- **Estimador grosseiro (÷ 3):** pode promover ao premium um prompt de ~1.800 tokens reais com muitos caracteres curtos, ou o contrário. Aceito: é uma regra simples, o limite está em configuração e a apresentação o declara hipótese.
- **`tools` só como sinal:** um cliente que manda `tools` recebe premium mas a ferramenta não é executada pelo modelo. Declarar no documento de arquitetura, junto do limite de streaming.
- **Ordem com o mascaramento:** até a change 4 o estimador lê o texto sem máscara. Há uma tarefa de ajuste na change 4 (registrar na spec dela).
- **Rota calculada, Plano lido no mesmo pedido:** sem cache, então custo de uma leitura de Plano por pedido (já existente pelo `ResolveUserStep`).

## Migration Plan

Sem banco. Ao aplicar: atualizar `docs/decisoes-mva.md` (alias `orbita-auto`, headers, precedência) e o `GLOSSARY.md` (Rota, `orbita-auto`); depois o código. Os testes existentes de `GET /v1/models` mudam (agora inclui `orbita-auto`), e os de `alias_not_allowed` e `unknown_model` seguem iguais. Rollback: remover o passo e a constante; nenhum dado a desfazer.

## Open Questions

- **`tools` ao Provedor real:** o adaptador Anthropic (change 3) deve encaminhar `tools` e devolver `tool_use`, ou o MVA aceita `tools` só como sinal de Rota? Proposta: só sinal, com limite declarado, por causa do corte de prazo.
- **Texto das ferramentas na estimativa:** definição de `tools` (nome e descrição) entra na conta? Proposta: não no MVA.
