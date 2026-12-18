# ADR-0001: Gateway agnóstico de provedor

- **Status:** Aceito para o MVA (revisão externa pendente)
- **Data:** 2026-12-10
- **Decisores:** Sabrina (Tech Lead)
- **Autoria:** rascunho assistido por IA (Claude), revisado e ajustado por Sabrina. Ver `AI-LOG.md`
- **Relacionados:** ADR-0002 (Isolamento multi-tenant), ADR-0003 (Agentes como unidade publicável)

---

## Contexto

O Gateway é a camada única de acesso a modelos de IA da Órbita. Ele aplica governança em todas as chamadas: tenant, roteamento, orçamento, mascaramento de dados pessoais e auditoria.

Na primeira versão, todos os modelos vêm da API da Anthropic. A escolha de provedor, porém, não é permanente:

- Clientes vão pedir outros provedores por contrato, preço, residência de dados ou preferência (OpenAI, Azure OpenAI, Bedrock, modelos próprios).
- Preços e qualidade mudam a cada trimestre. A Órbita precisa trocar de modelo sem reescrever o produto.
- A governança é o valor central da Órbita. Se ela ficar presa ao SDK de um provedor, cada novo provedor exige reimplementar orçamento, PII e auditoria.

**Requisito:** trocar os modelos da Anthropic por modelos da OpenAI não pode exigir alteração no código do Gateway.

## Direcionadores da decisão

1. **Troca por configuração:** mudar de provedor é editar catálogo e credenciais, sem mudar código.
2. **Governança única:** PII, rota, orçamento e auditoria são escritos uma vez e valem para qualquer provedor.
3. **Clientes estáveis:** quem consome o Gateway (Office, Dev, agentes, Claude Code) não percebe a troca de provedor.
4. **Garantia verificável:** a independência é comprovada por testes automatizados, não por convenção.
5. **MVA:** o mínimo de abstração própria que atende os quatro itens acima.

## Opções consideradas

### Opção 1: Usar o SDK da Anthropic direto no pipeline
- ✅ Menos código e acesso imediato a todos os recursos da Anthropic.
- ❌ Viola o requisito: trocar de provedor reescreve o pipeline inteiro.

### Opção 2: Modelo canônico próprio + interface própria de provedor (`IModelProvider`)
- ✅ Controle total sobre o contrato interno.
- ❌ Reimplementa o que o ecossistema .NET já padronizou: tipos de mensagem, streaming, tools e uso de tokens.
- ❌ Cada adaptador de provedor é escrito do zero.

### Opção 3: Núcleo sobre as abstrações do Microsoft.Extensions.AI (`IChatClient`) + adaptadores ⭐
- ✅ Abstração padrão do .NET, neutra em relação a provedor e mantida pela Microsoft.
- ✅ O SDK oficial da Anthropic expõe o `AnthropicClient` como `IChatClient`. Para a OpenAI, o pacote `Microsoft.Extensions.AI.OpenAI` faz o mesmo papel.
- ✅ Middlewares de `IChatClient` (telemetria, cache) podem ser compostos no pipeline.
- ❌ É um denominador comum: recursos específicos de um provedor precisam de uma porta de escape.
- ❌ Dependência da evolução da biblioteca da Microsoft.

### Opção 4: Colocar um gateway pronto na frente (LiteLLM ou similar)
- ✅ Dezenas de provedores prontos.
- ❌ A governança, que é o produto, passaria a depender de outro produto. Orçamento por equipe, PII brasileira e auditoria por tenant teriam de ser encaixadas em pontos de extensão de terceiros.
- ❌ Mais um componente para operar, com outro runtime (Python).
- ➡️ Pode aparecer depois como um *provedor* da Órbita (um adaptador a mais), não como o núcleo.

## Decisão

**Adotar a Opção 3.** O núcleo do Gateway depende apenas de `Microsoft.Extensions.AI.Abstractions` e de tipos da própria Órbita. Nenhum pacote de provedor entra no núcleo.

### 1. Camadas

```
Clientes (Office, Dev, agentes, Claude Code)
   │  formato da API da Anthropic (/v1/messages, /v1/models)
   ▼
Adaptador de entrada ── converte o formato de entrada ⇄ modelo canônico
   ▼
Núcleo (pipeline)      Auth → PII → Rota → Orçamento → [IChatClient] → Liquidação → Auditoria
   │                    só conhece: ChatMessage, ChatOptions, ChatResponse(Update),
   │                    UsageDetails + TenantContext, ModelAlias, RouteDecision
   ▼
Adaptadores de saída ── Anthropic │ Simulated (MVA) │ Foundry (Fase 2)   (um projeto cada)
```

**Ports and adapters leve.** O padrão vale só nos dois eixos que mudam de verdade: o provedor de modelo (porta de saída = `IChatClient`, sem interface própria) e o formato de entrada (hoje a API da Anthropic). O resto é núcleo concreto, sem camadas de domínio e aplicação separadas:

- **Projetos:** `Orbita.Gateway.Core` (pipeline, tipos canônicos e portas), `Orbita.Gateway.Data` (Postgres, EF Core, migrations e RLS), `Orbita.Providers.Simulated`, `Orbita.Providers.Anthropic` e `Orbita.Gateway.Api` (host, autenticação, adaptador de entrada e composição). O `Core` não referencia pacote de provedor **nem EF Core ou Npgsql** (teste de arquitetura).
- **Persistência não é porta de troca.** Reserva, Liquidação e auditoria compartilham uma transação Postgres com RLS (ADR-002 e ADR-004), então a costura é grossa: `IBudgetLedger` (`Reserve`, `Settle`, que já grava a linha de auditoria na mesma transação, e `Release`), implementada só em `Data`. A auditoria não é uma porta separada. `ICatalogStore` e `IUserDirectory` ficam como costuras de leitura, porque o roadmap as move para o banco e para o Keycloak.
- **Adaptador de entrada:** uma pasta e uma classe de mapeamento em `Orbita.Gateway.Api`, sem projeto próprio. Vira projeto quando existir o segundo formato (OpenAI, Fase 4).
- **Independência de provedor** é provada pelo Simulated e pelo teste de arquitetura. No MVA os dois modelos do desafio são dois aliases da mesma Anthropic, atendidos pelo catálogo e pela rota.

### 2. Modelo canônico

- **Conteúdo da conversa:** tipos do Microsoft.Extensions.AI (`ChatMessage`, `ChatOptions`, `ChatResponse`, `ChatResponseUpdate`, `UsageDetails`).
- **Metadados da Órbita:** `TenantContext` (tenant, equipe, usuário, frente), `ModelAlias`, `RouteDecision` (modelo escolhido e motivo), `CostEstimate`.
- O pipeline nunca lê nem escreve campos específicos de um provedor. O motivo de término da resposta, por exemplo, vive no vocabulário do `IChatClient`; só a borda do formato de entrada o converte para `stop_reason` (Anthropic).
- **Erros canônicos.** O núcleo só conhece status e código estável (`provider_error`, `provider_timeout`, `provider_rate_limited`, `streaming_not_supported`...). O adaptador de saída converte o erro do seu provedor para o código canônico, e a borda do formato de entrada o renderiza (no MVA, uma função para o formato Anthropic, com `error.code` e o header `x-orbita-error-code`). Quando existir um segundo formato de entrada, ele ganha a sua própria tradução, sem tocar no núcleo.
- **Streaming fora do MVA.** O pipeline recusa `stream: true` com `400 streaming_not_supported`, logo após a autenticação e com auditoria sem conteúdo. Os itens deste ADR que citam streaming (uso no último `ChatResponseUpdate`, retry antes do primeiro byte, teste de contrato com o SDK oficial em streaming) valem a partir da Fase 1.

### 3. Catálogo de modelos

Clientes e políticas usam **aliases da Órbita**. Só o catálogo sabe qual provedor está por trás:

```jsonc
// appsettings.json (preços ilustrativos: preencher com a página de preços do provedor)
"Orbita": {
  "Models": [
    { "Alias": "orbita-economico", "Provider": "anthropic", "UpstreamModel": "claude-haiku-5-5",
      "InputPricePerMTok": 0.0, "OutputPricePerMTok": 0.0 },
    { "Alias": "orbita-premium",   "Provider": "anthropic", "UpstreamModel": "claude-sonnet-5-5",
      "InputPricePerMTok": 0.0, "OutputPricePerMTok": 0.0 }
  ],
  "Providers": {
    "anthropic": { "ApiKeySecret": "orbita/anthropic-key" },
    "openai":    { "ApiKeySecret": "orbita/openai-key" }
  }
}
```

**Trocar para outro provedor (por exemplo, OpenAI via Foundry)** = mudar `Provider` e `UpstreamModel` dos aliases e cadastrar a chave. Políticas por tenant e frente, roteador, orçamento e auditoria não mudam.

### 4. Registro dos adaptadores

- Cada adaptador é um projeto (`Orbita.Providers.Anthropic`, `Orbita.Providers.Simulated` e, na Fase 2, `Orbita.Providers.Foundry`, que serve vários vendors; o SDK do Foundry também expõe `IChatClient`, **a confirmar** para o Claude hospedado lá) que registra um `IChatClient` **por chave** (keyed services), usando o nome do provedor como chave.
- Uma `ChatClientFactory` no núcleo resolve o cliente pela chave que vem do catálogo.
- O ponto de composição (`Program.cs`) referencia os adaptadores disponíveis. **Trocar entre adaptadores já existentes é só configuração.** Um provedor novo, ainda sem adaptador (por exemplo, Gemini), exige um projeto de adaptador novo, mas continua sem tocar no núcleo.

### 5. Porta de escape para recursos específicos

- Opções específicas de um provedor (cache de prompt, raciocínio estendido) ficam no catálogo, em um bloco `ProviderOptions` por alias.
- O adaptador traduz esse bloco para o SDK do provedor via `ChatOptions.AdditionalProperties`.
- O núcleo repassa o bloco sem interpretá-lo.

### 6. Uso de tokens e custo

- Todo adaptador devolve `UsageDetails` normalizado: tokens de entrada, de saída e, quando houver, de cache.
- No streaming, o uso chega no último `ChatResponseUpdate`, e a liquidação do orçamento acontece nesse momento.
- O custo é sempre calculado pelo núcleo com os preços do catálogo, nunca pelo adaptador.

## Garantias automatizadas

1. **Teste de arquitetura** (ArchUnitNET ou NetArchTest): o build falha se `Orbita.Gateway.Core` referenciar `Anthropic`, `OpenAI` ou qualquer pacote `Orbita.Providers.*`.
2. **Suíte de integração parametrizada por catálogo:** os mesmos testes rodam com um catálogo `simulado-como-anthropic` e outro `simulado-como-openai`, e devem produzir as mesmas decisões de rota, orçamento, PII e auditoria (`MessagesTests`, `RoutingTests` e `ProviderAgnosticismTests`). Os dois nomes usam o adaptador Simulated: a suíte prova que o núcleo não decide pelo nome do provedor, não que dois adaptadores reais se comportam igual. Hoje só existe o adaptador da Anthropic.
3. **Testes de contrato por adaptador:** cada adaptador real passa pela mesma bateria de testes (texto, streaming, uso de tokens, erro do provedor), rodada sob demanda com a chave real.
4. **Teste de contrato de entrada:** o SDK oficial da Anthropic para C#, apontado para o Gateway, funciona com e sem streaming. No MVA só sem streaming; a CLI Dev, que usa o SDK, já exercita esse caminho.
5. **Teste de provedor de formato diferente:** o Simulated finge um provedor cujo motivo de término e uso de tokens não seguem o vocabulário da Anthropic (por exemplo, `length` em vez de `max_tokens`), e o teste confere que a resposta chega ao cliente no formato Anthropic correto.

## O que trocamos (trade-offs)

| Ganhamos | Pagamos |
|---|---|
| Troca de provedor por configuração | Uma tradução a mais por chamada (entrada → canônico → provedor) |
| Governança escrita uma única vez | Recursos exclusivos de um provedor ficam atrás de uma porta de escape, não no caminho principal |
| Abstração padrão do .NET, sem framework próprio | Dependência da evolução do Microsoft.Extensions.AI |
| Clientes estáveis com aliases | O usuário vê `orbita-premium`, e não o nome comercial do modelo; isso exige documentar o mapeamento |
| Independência comprovada por teste | Mais uma suíte para manter (contrato por adaptador) |

## Riscos

- **Fidelidade do streaming com tools para o Claude Code.** (Fora do MVA: Claude Code, Codex e Cursor recebem `400 streaming_not_supported` até a Fase 1.) O Claude Code depende de eventos de streaming com chamadas de tool. Converter esses eventos para o modelo canônico e de volta é a parte mais arriscada da decisão.
  - *Mitigação:* teste de contrato com o SDK oficial em streaming e um teste de fumaça com o Claude Code.
  - *Plano B:* um modo de "mesmo formato" quando a entrada e o provedor falam o mesmo protocolo. O corpo é repassado quase intacto, mas o pipeline continua aplicando PII, rota, orçamento e auditoria sobre a visão canônica. O modo é registrado neste ADR se for necessário.
- **A troca de provedor muda o comportamento, mesmo sem mudar o código.** Qualidade, tokenização e custo variam entre provedores. *Mitigação:* os evals de qualidade rodam sempre que o catálogo muda.
- **Agentes de código feitos para um provedor específico.** O Claude Code foi desenhado para modelos Claude. Apontado para aliases servidos pela OpenAI, ele pode funcionar mal. Isso é uma limitação do cliente, não do Gateway, e deve estar documentado.

## Simples de propósito (MVA)

| Hoje (MVA) | Reforço | Sinal de que chegou a hora |
|---|---|---|
| Catálogo em `appsettings.json` | Catálogo em banco, editável por tenant | Primeiro cliente querendo trazer o próprio provedor ou chave (BYOK) |
| Adaptadores referenciados no `Program.cs` | Adaptadores carregados como plugins | Mais de 4 provedores ou adaptadores mantidos por terceiros |
| Um provedor por alias | Failover e balanceamento entre provedores por alias | Primeiro incidente de indisponibilidade afetando clientes |
| Só o formato da Anthropic na entrada, em uma pasta do `Api` | Adaptador de entrada no formato OpenAI, em projeto próprio | Primeiro cliente com ferramentas que só falam o formato OpenAI |
| Rate limit e limite de simultâneos, ambos por Usuário e contados no Postgres (Reservas na janela e em aberto), com folga pequena sob concorrência | Rate limit por Tenant (teto agregado), limite por Plano, contador atômico com lock ou Redis | Primeiro SLA contratado (Tenant), ou folga observada acima do tolerável |
| Sem idempotência (pedido repetido é cobrado duas vezes) | `Idempotency-Key` opcional, com `409` e `422` e sem reenviar a resposta (Fase 1); reenvio da resposta depois, com decisão sobre conteúdo (Fase 2) | Retries do cliente acima de um limite no piloto, ou o faturamento por uso, o que vier primeiro |
| Retry simples e sem circuit breaker | Circuit breaker e failover entre provedores | Primeiro incidente de indisponibilidade afetando clientes (Fase 3) |

## Consequências

- **Positivas:** a Órbita negocia com provedores sem reescrever o produto, e toda a governança é reaproveitada. A frase "trocar de provedor é configuração" pode ser demonstrada ao vivo.
- **Negativas:** há uma camada de tradução a manter, e o streaming com tools exige atenção e testes dedicados.
- **Neutras:** o formato de entrada (Anthropic) é uma decisão separada da escolha de provedor e pode ganhar adaptadores adicionais sem impacto no núcleo.

## Critérios de aceite (insumo para a spec no OpenSpec)

1. **Dado** o catálogo com `orbita-premium` apontando para a Anthropic, **quando** o mesmo alias passa a apontar para a OpenAI só por configuração, **então** a suíte de integração passa sem nenhuma alteração de código.
2. **Dado** o projeto `Orbita.Gateway.Core`, **quando** o teste de arquitetura roda, **então** ele falha se houver referência a qualquer pacote de provedor.
3. **Dado** um pedido com o alias `orbita-economico`, **quando** o Gateway responde, **então** a auditoria registra o alias, o provedor e o modelo no provedor.
4. **Dado** um pedido com um nome de modelo que não existe no catálogo, **quando** ele chega ao Gateway, **então** a resposta é `400 unknown_model` e nada é enviado a nenhum provedor.
5. **Dado** uma resposta em streaming de qualquer adaptador, **quando** o stream termina, **então** o uso de tokens é normalizado e o orçamento é liquidado com o custo calculado pelos preços do catálogo.
6. **Dado** um erro do provedor (timeout, `429` ou 5xx), **quando** o adaptador o recebe, **então** o Gateway tenta no máximo uma vez mais (só antes do primeiro byte do stream), e se falhar devolve `502 provider_error`, `504 provider_timeout` ou, se o esgotamento for por `429` do provedor, `429 provider_rate_limited` (com `retry-after`) no formato de entrada, libera a reserva de orçamento e registra a falha na auditoria.

## Questões em aberto

Decididas em 2026-12-11:

- [x] Aliases visíveis ao usuário: sim, `/v1/models` lista só os aliases permitidos pelo **Plano** do usuário; o servidor mantém `403 alias_not_allowed`.
- [x] Modelo canônico: usar os tipos do Microsoft.Extensions.AI diretamente; envolver só se a biblioteca mudar de forma incompatível.
- [x] Modo "mesmo formato": só entra se o teste de fumaça com o Claude Code falhar (atrás de feature flag).
- [x] Preço por alias fixo no catálogo, com a data da consulta e marcado como "a preencher" até confirmação.